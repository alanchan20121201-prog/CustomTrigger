using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using CustomTrigger.Actions;
using CustomTrigger.Data;
using CustomTrigger.Editing;
using CustomTrigger.Models;
using CustomTrigger.Services;
using CustomTrigger.UI;
using MediaColor = System.Windows.Media.Color;
using WpfCursors = System.Windows.Input.Cursors;
using WpfRectangle = System.Windows.Shapes.Rectangle;
using WpfPath = System.Windows.Shapes.Path;
using MediaFontFamily = System.Windows.Media.FontFamily;

namespace CustomTrigger;

public sealed record BlockDragTrace(
    string Event,
    string? SourceId,
    BlockDropTarget? Target,
    string? Detail = null);

internal sealed record DropTargetMarkerHit(BlockDropTarget Target, Rect Bounds);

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
        [RuleTypes.Hotkey] = "全域快捷鍵",
        [RuleTypes.ProcessStart] = "程式啟動",
        [RuleTypes.ProcessStop] = "程式結束",
        [RuleTypes.Boot] = "開機",
        [RuleTypes.Idle] = "閒置",
        [RuleTypes.SessionLock] = "鎖屏／解鎖",
        [RuleTypes.AudioDevice] = "音訊裝置",
        [RuleTypes.PowerSource] = "電源",
        [RuleTypes.FolderChange] = "資料夾變動"
    };

    private readonly AppController _controller;
    private readonly BlockEditorModel _model;
    private readonly List<MarkerInfo> _markers = [];
    private readonly Dictionary<string, ScrollableCard> _blockCards =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, BlockSelectionOutline> _blockCardOutlines =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, BlockCardContext> _blockCardContexts =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, WpfRectangle> _containerOutlines =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Button> _panelItemButtons = [];
    private readonly List<Button> _triggerChipButtons = [];
    private bool _suppressModelChanged;
    private bool _dragCommitted;
    private bool _dragCandidate;
    private bool _dragActive;
    private bool _endingDrag;
    private bool _recordingHotkey;
    private bool _showTriggerParameters;
    private bool _closingTriggerParameters;
    private Action<JsonNode?>? _activeValueInserter;
    private bool _isDirty;
    private bool _suppressDirty;
    private bool _closingPanel;
    private string? _dragBlockId;
    private Button? _dragHandle;
    private ScrollableCard? _dragSourceCard;
    private Grid? _triggerParameterGrid;
    private BlockDropTarget? _dragTarget;
    private BlockDropTarget? _lastTraceTarget;
    private string? _lastTraceDetail;
    private Point _dragStart;
    private ValidationResult? _lastValidation;
    private BlockDropTarget _pendingInsertionTarget;
    private FrameworkElement? _panelFocusSource;
    private Button? _addBlockButton;
    private int _panelSelectedIndex = -1;
    private int _activeTriggerChipIndex;
    private TextBlock? _triggerErrorText;
    private DispatcherTimer? _toastTimer;

    public RuleEditorWindow(AppController controller, Rule rule,
        PlusPanelTab? initialPanelTab = null)
    {
        _controller = controller;
        _model = new BlockEditorModel(rule.Clone());
        _pendingInsertionTarget = BlockDropTarget.EndOfRoot(_model.Rule.Blocks.Count);
        InitializeComponent();
        foreach (string blockId in _controller.Paths.EditorExpandedBlockIds)
        {
            if (BlockEditorModel.FindBlock(_model.Rule.Blocks, blockId) is not null)
            {
                _model.SetExpanded(blockId, true);
            }
        }
        _suppressDirty = true;
        NameTextBox.Text = _model.Rule.Name;
        NameTextBox.ToolTip = _model.Rule.Name;
        _suppressDirty = false;
        _model.Changed += Model_Changed;
        _model.SelectionChanged += Model_SelectionChanged;
        _model.ExpansionChanged += Model_ExpansionChanged;
        PreviewMouseMove += Window_PreviewMouseMove;
        PreviewMouseLeftButtonUp += Window_PreviewMouseLeftButtonUp;
        LostMouseCapture += Window_LostMouseCapture;
        BuildTriggerEditor();
        RebuildCanvas();
        if (initialPanelTab is PlusPanelTab tab)
        {
            Loaded += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
                OpenPlusPanel(tab, BlockDropTarget.EndOfRoot(_model.Rule.Blocks.Count),
                    TriggerRow, panelOpenedByControlF: false)));
        }
    }

    public Rule DraftRule => _model.Rule.Clone();
    public bool HasSelectedTrigger => !string.IsNullOrWhiteSpace(_model.Rule.Trigger.Type);
    public bool IsBlankCanvas => !HasSelectedTrigger && _model.Rule.Blocks.Count == 0;
    public bool CanSaveOrRun => CanSaveOrRunRule(_model.Rule);
    public bool IsBlankCanvasHintVisible => BlankCanvasHintText.Visibility == Visibility.Visible;
    public bool IsBottomAddRowEnabled => _addBlockButton?.IsEnabled == true;
    public bool IsBottomAddRowFocusable => _addBlockButton?.Focusable == true;
    public string BottomAddAutomationName =>
        _addBlockButton is null ? "" : AutomationProperties.GetName(_addBlockButton);
    public string BottomAddHelpText =>
        _addBlockButton is null ? "" : AutomationProperties.GetHelpText(_addBlockButton);
    public bool IsSaveEnabled => SaveButton.IsEnabled;
    public bool IsTestEnabled => TestButton.IsEnabled;
    internal bool IsDirty => _isDirty;
    internal int UndoCount => _model.UndoCount;
    internal bool IsPointerDragActive => _dragActive;
    internal int VisibleInsertionMarkerCount =>
        _markers.Count(marker => marker.Line.Visibility == Visibility.Visible);
    internal int CanvasRebuildCount { get; private set; }
    internal string? SelectedBlockId => _model.SelectedBlockId;
    internal string? LastFocusRequestedBlockId { get; private set; }
    internal bool HasKeyboardFocus => IsKeyboardFocusWithin ||
        (_blockCards.Values.Any(card => card.IsKeyboardFocusWithin));
    public bool IsPlusPanelOpen => ModalLayer.Visibility == Visibility.Visible;
    public PlusPanelTab CurrentPlusPanelTab => SelectedPanelTab;
    public int RenderedBlockCount => _blockCards.Count;
    internal Grid? TriggerParameterGrid => _triggerParameterGrid;
    public event EventHandler<BlockDragTrace>? DragTrace;

    public static bool CanSaveOrRunRule(Rule rule) =>
        !string.IsNullOrWhiteSpace(rule.Trigger.Type);

    internal void SelectTriggerForSmoke(string type)
    {
        ApplyTriggerType(type, preserveParametersForSameType: true);
    }

    internal void QueueBlockExpansion(string blockId)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            if (BlockEditorModel.FindBlock(_model.Rule.Blocks, blockId) is null)
            {
                return;
            }
            _model.ExpandAndSelect(blockId);
        }));
    }

    internal void PrepareCaptureState(string? expandedBlockId, bool openTriggerParameters)
    {
        if (!HasSelectedTrigger)
        {
            ApplyTriggerType(RuleTypes.Usb, preserveParametersForSameType: true);
        }
        if (expandedBlockId is not null)
        {
            _model.SetExpanded(expandedBlockId, true);
            _model.Select(expandedBlockId);
        }
        _showTriggerParameters = openTriggerParameters;
        BuildTriggerEditor();
        RebuildCanvas();
    }

    internal void PrepareCapturePlusPanel(string query)
    {
        if (!HasSelectedTrigger)
        {
            ApplyTriggerType(RuleTypes.Usb, preserveParametersForSameType: true);
        }
        OpenPlusPanel(PlusPanelTab.Blocks,
            BlockDropTarget.EndOfRoot(_model.Rule.Blocks.Count),
            TriggerRow, panelOpenedByControlF: false);
        PanelSearchTextBox.Text = query;
        BuildPanelContent();
        PanelScrim.Opacity = 1;
        PlusPanel.Opacity = 1;
        PlusPanelScale.ScaleX = 1;
        PlusPanelScale.ScaleY = 1;
    }

    internal void ShowCaptureToast(string message) => ShowToast(message);

    internal void PrepareCaptureToast(string message)
    {
        _toastTimer?.Stop();
        ToastText.Text = message;
        ToastHost.Visibility = Visibility.Visible;
        ToastHost.Opacity = 1;
        ToastHost.RenderTransform = new TranslateTransform();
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
        MarkDirty();
        RebuildCanvas();
    }

    private void Model_SelectionChanged(object? sender, EventArgs e)
    {
        UpdateCardSelectionStyles();
        UpdateEditorState();
        UpdateStatusBar();
    }

    private void Model_ExpansionChanged(string blockId)
    {
        if (!_blockCardContexts.TryGetValue(blockId, out BlockCardContext? context) ||
            !_blockCards.TryGetValue(blockId, out ScrollableCard? currentCard))
        {
            RebuildCanvas();
            return;
        }
        StepDefinition? block = BlockEditorModel.FindBlock(_model.Rule.Blocks, blockId);
        if (block is null)
        {
            RebuildCanvas();
            return;
        }

        if (context.Body.Children.Count > 1)
        {
            UIElement oldContent = context.Body.Children[1];
            RemoveCardRegistrations(oldContent);
            context.Body.Children.RemoveAt(1);
        }

        bool expanded = _model.IsExpanded(blockId);
        bool container = RuleTypes.ContainerTypes.Contains(block.Type);
        currentCard.MaxHeight = expanded
            ? container ? double.PositiveInfinity : M15DesignSystem.BlockMaxHeight
            : M15DesignSystem.BlockRowMaxHeight;
        AutomationProperties.SetName(currentCard,
            M15DesignSystem.BlockAutomationName(block, context.Index, context.Depth, expanded));
        if (expanded)
        {
            context.Body.Children.Add(BuildExpandedContent(block, context.Depth, context.Summary));
        }
        UpdateCardSelectionStyles();
        UpdateEditorState();
    }

    private void RemoveCardRegistrations(DependencyObject root)
    {
        string[] cardIds = _blockCards
            .Where(pair => IsWithinVisualTree(root, pair.Value))
            .Select(pair => pair.Key)
            .ToArray();
        foreach (string id in cardIds)
        {
            _blockCards.Remove(id);
            _blockCardOutlines.Remove(id);
            _blockCardContexts.Remove(id);
            _containerOutlines.Remove(id);
        }
        _markers.RemoveAll(marker => IsWithinVisualTree(root, marker.Marker));
    }

    private void UpdateCardSelectionStyles()
    {
        foreach ((string id, ScrollableCard card) in _blockCards)
        {
            bool selected = id.Equals(_model.SelectedBlockId,
                StringComparison.OrdinalIgnoreCase);
            bool hasError = _lastValidation?.Issues.Any(issue => issue.BlockId == id) == true;
            card.BorderThickness = new Thickness(0);
            card.BorderBrush = Brushes.Transparent;
            SetCardOutline(id, hasError
                ? (Brush)FindResource("DangerBrush")
                : selected ? (Brush)FindResource("PrimaryBrush") : (Brush)FindResource("BorderBrush"),
                hasError || selected ? 2 : 1);
        }
    }

    private void SetCardOutline(string blockId, Brush brush, double thickness)
    {
        if (_blockCardOutlines.TryGetValue(blockId, out BlockSelectionOutline? outline))
        {
            outline.Stroke = brush;
            outline.StrokeThickness = thickness;
        }
    }

    private static bool IsWithinVisualTree(DependencyObject root, DependencyObject candidate)
    {
        for (DependencyObject? current = candidate; current is not null;
             current = VisualTreeHelper.GetParent(current))
        {
            if (ReferenceEquals(current, root))
            {
                return true;
            }
        }
        return false;
    }

    private void NameTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_model is not null)
        {
            NameTextBox.ToolTip = NameTextBox.Text;
            if (_model.Rule.Name != NameTextBox.Text)
            {
                _model.Rule.Name = NameTextBox.Text;
                if (!_suppressDirty)
                {
                    MarkDirty();
                }
            }
        }
    }

    private void ApplyTriggerType(string type, bool preserveParametersForSameType = true)
    {
        if (type == RuleTypes.None)
        {
            _model.Rule.Trigger.Type = RuleTypes.None;
            _model.Rule.Trigger.Params = new JsonObject();
            _model.Rule.Trigger.CooldownSeconds = 30;
            BuildTriggerEditor();
            MarkDirty();
            RebuildCanvas();
            UpdateEditorState();
            return;
        }
        if (preserveParametersForSameType &&
            _model.Rule.Trigger.Type.Equals(type, StringComparison.OrdinalIgnoreCase))
        {
            _showTriggerParameters = true;
            RebuildCanvas();
            return;
        }
        _model.Rule.Trigger.Type = type;
        _model.Rule.Trigger.Params = NewTriggerParams(type);
        _model.Rule.Trigger.CooldownSeconds = type switch
        {
            RuleTypes.Time or RuleTypes.Boot => 0,
            RuleTypes.FolderChange => 30,
            RuleTypes.Usb => 30,
            RuleTypes.Wifi or RuleTypes.App or RuleTypes.ProcessStart or RuleTypes.ProcessStop or
                RuleTypes.Idle or RuleTypes.SessionLock or RuleTypes.AudioDevice or
                RuleTypes.PowerSource => 60,
            RuleTypes.Hotkey => 1,
            _ => 60
        };
        _showTriggerParameters = true;
        BuildTriggerEditor();
        MarkDirty();
        RebuildCanvas();
        UpdateEditorState();
    }

    private void BuildTriggerEditor()
    {
        TriggerParamsContentPanel.Children.Clear();
        _triggerParameterGrid = null;
        if (!HasSelectedTrigger)
        {
            return;
        }
        Grid fields = new()
        {
            HorizontalAlignment = HorizontalAlignment.Left
        };
        fields.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = new GridLength(M15DesignSystem.TriggerParameterWideWidth)
        });
        fields.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = new GridLength(M15DesignSystem.TriggerParameterNarrowWidth)
        });
        _triggerParameterGrid = fields;
        JsonObject parameters = _model.Rule.Trigger.Params;
        switch (_model.Rule.Trigger.Type)
        {
            case RuleTypes.Usb:
                fields.Children.Add(TriggerField("磁碟標籤（選填）", "volumeLabel", parameters));
                fields.Children.Add(TriggerField("磁碟代號（選填）", "driveLetter", parameters));
                break;
            case RuleTypes.Wifi:
                fields.Children.Add(TriggerField("SSID 清單（逗號或換行）", "ssids",
                    parameters, multiline: true));
                break;
            case RuleTypes.Time:
                fields.Children.Add(TriggerComboField("模式", "mode", parameters,
                    [("每天", "daily"), ("每週", "weekly"), ("一次", "once")]));
                fields.Children.Add(TriggerField("時間（HH:MM）", "time", parameters));
                fields.Children.Add(TriggerWeekdaysField(parameters));
                if (PrivacyMasker.GetString(parameters, "mode") == "once")
                {
                    fields.Children.Add(TriggerField("日期（YYYY-MM-DD）", "date", parameters));
                }
                break;
            case RuleTypes.App:
                fields.Children.Add(TriggerField("執行檔名", "exeName", parameters));
                break;
            case RuleTypes.Hotkey:
                fields.Children.Add(HotkeyEditor(parameters));
                break;
            case RuleTypes.ProcessStart:
            case RuleTypes.ProcessStop:
                fields.Children.Add(TriggerTextWithBrowse("程式名稱", "processName", parameters,
                    browseFile: true));
                break;
            case RuleTypes.Boot:
                fields.Children.Add(TriggerNumericField("延遲秒數（0 到 600）", "delaySeconds",
                    parameters, "秒", 30));
                break;
            case RuleTypes.Idle:
                fields.Children.Add(TriggerComboField("模式", "mode", parameters,
                    [("開始閒置", "start"), ("結束閒置", "end")]));
                if (PrivacyMasker.GetString(parameters, "mode") != "end")
                {
                    fields.Children.Add(TriggerNumericField("門檻（1 到 120）", "thresholdMinutes",
                        parameters, "分鐘", 10));
                }
                break;
            case RuleTypes.SessionLock:
                fields.Children.Add(TriggerComboField("模式", "mode", parameters,
                    [("鎖定", "lock"), ("解鎖", "unlock")]));
                break;
            case RuleTypes.AudioDevice:
                fields.Children.Add(TriggerComboField("模式", "mode", parameters,
                    [("連接", "connect"), ("移除", "disconnect")]));
                break;
            case RuleTypes.PowerSource:
                fields.Children.Add(TriggerComboField("模式", "mode", parameters,
                    [("接上 AC", "ac"), ("改用電池", "battery")]));
                break;
            case RuleTypes.FolderChange:
                fields.Children.Add(TriggerTextWithBrowse("資料夾路徑", "path", parameters,
                    browseFile: false));
                fields.Children.Add(TriggerField("篩選（例如 *.*）", "filter", parameters));
                fields.Children.Add(TriggerCheckboxField("含子資料夾", "includeSubdirectories",
                    parameters, false));
                fields.Children.Add(TriggerEventsField(parameters));
                break;
        }
        fields.Children.Add(TriggerField("冷卻秒數", "cooldown", parameters,
            getOverride: () => _model.Rule.Trigger.CooldownSeconds.ToString(),
            setOverride: value => _model.Rule.Trigger.CooldownSeconds =
                int.TryParse(value, out int parsed) ? Math.Max(0, parsed) : 0));

        ValidationResult triggerValidation = RuleValidator.ValidateTriggerOnly(_model.Rule.Trigger,
            combination => _controller.CanUseHotkey(combination, _model.Rule.Id),
            _controller.Rules, _model.Rule);
        _triggerErrorText = new TextBlock
        {
            Text = triggerValidation.Errors.FirstOrDefault() ?? "",
            FontSize = 12,
            Foreground = (Brush)FindResource("DangerBrush"),
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = M15DesignSystem.TriggerParameterWideWidth * 2,
            Margin = new Thickness(0, 6, 0, 0)
        };
        AutomationProperties.SetName(_triggerErrorText, triggerValidation.Errors.FirstOrDefault() ?? "");
        AutomationProperties.SetLiveSetting(_triggerErrorText, AutomationLiveSetting.Polite);
        fields.Children.Add(_triggerErrorText);
        SaveButton.IsEnabled = HasSelectedTrigger && triggerValidation.IsValid;
        TestButton.IsEnabled = HasSelectedTrigger && triggerValidation.IsValid;
        for (int index = 0; index < fields.Children.Count; index++)
        {
            if (fields.Children[index] is not FrameworkElement field)
            {
                continue;
            }
            int column = index == 0 ? 0 : 1;
            int fieldRow = index / 2;
            while (fields.RowDefinitions.Count <= fieldRow)
            {
                fields.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }
            double width = column == 0
                ? M15DesignSystem.TriggerParameterWideWidth
                : M15DesignSystem.TriggerParameterNarrowWidth;
            field.Width = width;
            field.HorizontalAlignment = HorizontalAlignment.Left;
            if (field is StackPanel wrapper &&
                wrapper.Children.OfType<TextBox>().SingleOrDefault() is TextBox textBox)
            {
                textBox.Width = width;
                textBox.HorizontalAlignment = HorizontalAlignment.Left;
            }
            else if (field is StackPanel hotkeyWrapper &&
                     hotkeyWrapper.Children.OfType<DockPanel>().SingleOrDefault() is DockPanel panel)
            {
                panel.Width = width;
            }
            Grid.SetColumn(field, column);
            Grid.SetRow(field, fieldRow);
        }
        TriggerParamsContentPanel.Children.Add(fields);
        if (TriggerOutputCatalog.For(_model.Rule.Trigger.Type).Count > 0)
        {
            TriggerParamsContentPanel.Children.Add(TriggerOutputChips(_model.Rule.Trigger.Type));
        }
    }

    /// <summary>v1.3 output chips: focusable, Enter/Space inserts into the last focused value field.</summary>
    private FrameworkElement TriggerOutputChips(string triggerType)
    {
        StackPanel section = new() { Margin = new Thickness(0, 6, 0, 4) };
        section.Children.Add(new TextBlock
        {
            Text = "觸發器輸出（可在參數與條件中引用）",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("MutedBrush"),
            Margin = new Thickness(0, 0, 0, 4)
        });
        WrapPanel chips = new();
        string prefix = TriggerOutputCatalog.PrefixFor(triggerType);
        foreach (TriggerOutputDescriptor descriptor in TriggerOutputCatalog.For(triggerType))
        {
            string reference = $"{prefix}.{descriptor.Name}";
            Button chip = new()
            {
                Content = reference,
                Margin = new Thickness(0, 0, 6, 6),
                Padding = new Thickness(8, 2, 8, 2),
                MinHeight = 28,
                ToolTip = $"{descriptor.Label}（{TypeName(descriptor.Kind)}）；點一下插入到最後聚焦的參數欄位"
            };
            AutomationProperties.SetName(chip,
                $"觸發器輸出、{descriptor.Label}、{reference}、目前值：無（尚未執行）、" +
                $"可用：執行時判定、型別{TypeName(descriptor.Kind)}");
            AutomationProperties.SetHelpText(chip, $"插入 {reference}");
            chip.Click += (_, _) => InsertTriggerOutput(reference);
            chips.Children.Add(chip);
        }
        section.Children.Add(chips);
        return section;
    }

    private void InsertTriggerOutput(string reference)
    {
        if (_activeValueInserter is null)
        {
            MessageBox.Show(this, "請先點一下要填入的參數欄位，再點觸發器輸出。",
                "CustomTrigger", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        _activeValueInserter(ValueExpression.TriggerLiteral(reference));
    }

    private static string TypeName(TriggerOutputKind kind) => kind switch
    {
        TriggerOutputKind.Number => "數字",
        TriggerOutputKind.Bool => "布林",
        _ => "文字"
    };

    private FrameworkElement TriggerField(string label, string key, JsonObject parameters,
        bool multiline = false, Func<string>? getOverride = null, Action<string>? setOverride = null)
    {
        TextBox textBox = new()
        {
            Text = getOverride?.Invoke() ?? PrivacyMasker.GetString(parameters, key),
            AcceptsReturn = multiline,
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
            Height = multiline ? double.NaN : M15DesignSystem.FieldHeight,
            MinHeight = M15DesignSystem.FieldHeight,
            MaxHeight = multiline ? M15DesignSystem.FieldMaxHeight : M15DesignSystem.FieldHeight,
            VerticalScrollBarVisibility = multiline
                ? ScrollBarVisibility.Auto
                : ScrollBarVisibility.Hidden,
            VerticalContentAlignment = multiline
                ? VerticalAlignment.Top
                : VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Stretch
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
            MarkDirty();
            RefreshTriggerValidation();
        };
        StackPanel wrapper = new()
        {
            Margin = new Thickness(0, 0, 0, 10),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        wrapper.Children.Add(new TextBlock
        {
            Text = label,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 4)
        });
        wrapper.Children.Add(textBox);
        AutomationProperties.SetName(textBox, label);
        AutomationProperties.SetHelpText(textBox, label);
        return wrapper;
    }

    private FrameworkElement TriggerNumericField(string label, string key, JsonObject parameters,
        string unit, int fallback)
    {
        TextBox textBox = new()
        {
            Text = PrivacyMasker.GetInt(parameters, key, fallback).ToString(),
            Height = M15DesignSystem.FieldHeight,
            MinHeight = M15DesignSystem.FieldHeight,
            MaxHeight = M15DesignSystem.FieldHeight,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        textBox.TextChanged += (_, _) =>
        {
            if (int.TryParse(textBox.Text, out int value))
            {
                parameters[key] = value;
            }
            MarkDirty();
            RefreshTriggerValidation();
        };
        DockPanel input = new();
        DockPanel.SetDock(textBox, Dock.Left);
        input.Children.Add(textBox);
        input.Children.Add(new TextBlock
        {
            Text = unit,
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        StackPanel wrapper = FieldWrapper(label);
        wrapper.Children.Add(input);
        AutomationProperties.SetName(textBox, $"{label}，{unit}");
        return wrapper;
    }

    private FrameworkElement TriggerComboField(string label, string key, JsonObject parameters,
        IReadOnlyList<(string Text, string Value)> options)
    {
        ComboBox combo = new()
        {
            Height = M15DesignSystem.FieldHeight,
            MinHeight = M15DesignSystem.FieldHeight,
            MaxHeight = M15DesignSystem.FieldHeight
        };
        string selected = PrivacyMasker.GetString(parameters, key);
        foreach ((string text, string value) in options)
        {
            ComboBoxItem item = new() { Content = text, Tag = value };
            combo.Items.Add(item);
            if (value == selected)
            {
                combo.SelectedItem = item;
            }
        }
        if (combo.SelectedItem is null && combo.Items.Count > 0)
        {
            combo.SelectedIndex = 0;
            parameters[key] = options[0].Value;
        }
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is ComboBoxItem { Tag: string value })
            {
                parameters[key] = value;
                MarkDirty();
                if (key == "mode")
                {
                    BuildTriggerEditor();
                    RebuildCanvas();
                    UpdateEditorState();
                }
                else
                {
                    RefreshTriggerValidation();
                }
            }
        };
        StackPanel wrapper = FieldWrapper(label);
        wrapper.Children.Add(combo);
        AutomationProperties.SetName(combo, label);
        return wrapper;
    }

    private FrameworkElement TriggerCheckboxField(string label, string key, JsonObject parameters,
        bool fallback)
    {
        bool value = fallback;
        try
        {
            value = parameters[key]?.GetValue<bool>() ?? fallback;
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException)
        {
        }
        CheckBox check = new()
        {
            Content = label,
            IsChecked = value,
            MinHeight = 18,
            VerticalAlignment = VerticalAlignment.Center
        };
        check.Checked += (_, _) =>
        {
            parameters[key] = true;
            MarkDirty();
            RefreshTriggerValidation();
        };
        check.Unchecked += (_, _) =>
        {
            parameters[key] = false;
            MarkDirty();
            RefreshTriggerValidation();
        };
        AutomationProperties.SetName(check, label);
        StackPanel wrapper = FieldWrapper(label);
        wrapper.Children.Add(check);
        return wrapper;
    }

    private FrameworkElement TriggerTextWithBrowse(string label, string key, JsonObject parameters,
        bool browseFile)
    {
        TextBox textBox = new()
        {
            Text = PrivacyMasker.GetString(parameters, key),
            Height = M15DesignSystem.FieldHeight,
            MinHeight = M15DesignSystem.FieldHeight,
            MaxHeight = M15DesignSystem.FieldHeight,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        textBox.TextChanged += (_, _) =>
        {
            parameters[key] = textBox.Text;
            MarkDirty();
            RefreshTriggerValidation();
        };
        Button browse = new()
        {
            Width = 32,
            Height = 32,
            MinWidth = 32,
            Margin = new Thickness(6, 0, 0, 0),
            Content = LucideIcons.Create("folder-open", 16,
                (Brush)FindResource("TextSecondaryBrush"))
        };
        AutomationProperties.SetName(browse, browseFile ? "選擇程式" : "選擇資料夾");
        browse.Click += (_, _) =>
        {
            if (browseFile)
            {
                Microsoft.Win32.OpenFileDialog dialog = new()
                {
                    Filter = "程式 (*.exe)|*.exe|所有檔案 (*.*)|*.*",
                    CheckFileExists = true
                };
                if (dialog.ShowDialog(this) == true)
                {
                    textBox.Text = Path.GetFileName(dialog.FileName);
                }
            }
            else
            {
                Microsoft.Win32.OpenFolderDialog dialog = new();
                if (dialog.ShowDialog(this) == true)
                {
                    textBox.Text = dialog.FolderName;
                }
            }
        };
        DockPanel input = new();
        DockPanel.SetDock(browse, Dock.Right);
        input.Children.Add(browse);
        input.Children.Add(textBox);
        StackPanel wrapper = FieldWrapper(label);
        wrapper.Children.Add(input);
        AutomationProperties.SetName(textBox, label);
        return wrapper;
    }

    private FrameworkElement TriggerWeekdaysField(JsonObject parameters)
    {
        string[] names = ["日", "一", "二", "三", "四", "五", "六"];
        WrapPanel checks = new();
        for (int day = 0; day < 7; day++)
        {
            int current = day;
            bool selected = parameters["weekdays"] is JsonArray days &&
                            days.Any(node => node?.ToString() == current.ToString());
            CheckBox check = new()
            {
                Content = names[day],
                IsChecked = selected,
                Width = 30,
                Margin = new Thickness(0, 0, 2, 0)
            };
            AutomationProperties.SetName(check, $"星期{names[day]}");
            check.Checked += (_, _) => SetWeekday(parameters, current, true);
            check.Unchecked += (_, _) => SetWeekday(parameters, current, false);
            checks.Children.Add(check);
        }
        StackPanel wrapper = FieldWrapper("星期");
        wrapper.Children.Add(checks);
        return wrapper;
    }

    private FrameworkElement TriggerEventsField(JsonObject parameters)
    {
        string[][] choices = [["新增", "created"], ["修改", "changed"], ["刪除", "deleted"],
            ["重新命名", "renamed"]];
        WrapPanel checks = new();
        foreach (string[] choice in choices)
        {
            string value = choice[1];
            bool selected = parameters["events"] is not JsonArray events || events.Count == 0 ||
                            events.Any(node => node?.ToString() == value);
            CheckBox check = new()
            {
                Content = choice[0],
                IsChecked = selected,
                Width = 72
            };
            AutomationProperties.SetName(check, $"事件：{choice[0]}");
            check.Checked += (_, _) => SetFolderEvent(parameters, value, true);
            check.Unchecked += (_, _) => SetFolderEvent(parameters, value, false);
            checks.Children.Add(check);
        }
        StackPanel wrapper = FieldWrapper("事件");
        wrapper.Children.Add(checks);
        return wrapper;
    }

    private StackPanel FieldWrapper(string label) => new()
    {
        Margin = new Thickness(0, 0, 0, 10),
        HorizontalAlignment = HorizontalAlignment.Stretch,
        Children =
        {
            new TextBlock
            {
                Text = label,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 4)
            }
        }
    };

    private void SetWeekday(JsonObject parameters, int day, bool selected)
    {
        int[] current = parameters["weekdays"] is JsonArray values
            ? values.Select(node => int.TryParse(node?.ToString(), out int parsed) ? parsed : -1)
                .Where(value => value is >= 0 and <= 6)
                .ToArray()
            : [];
        int[] updated = selected
            ? current.Append(day).Distinct().Order().ToArray()
            : current.Where(value => value != day).ToArray();
        parameters["weekdays"] = new JsonArray(updated
            .Select(value => (JsonNode?)JsonValue.Create(value)).ToArray());
        MarkDirty();
        RefreshTriggerValidation();
    }

    private void SetFolderEvent(JsonObject parameters, string value, bool selected)
    {
        string[] current = parameters["events"] is JsonArray values
            ? values.Select(node => node?.ToString() ?? "").Where(item => item.Length > 0).ToArray()
            : [];
        string[] updated = selected
            ? current.Append(value).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
            : current.Where(item => !item.Equals(value, StringComparison.OrdinalIgnoreCase)).ToArray();
        parameters["events"] = new JsonArray(updated
            .Select(item => (JsonNode?)JsonValue.Create(item)).ToArray());
        MarkDirty();
        RefreshTriggerValidation();
    }

    private void RefreshTriggerValidation()
    {
        ValidationResult result = RuleValidator.ValidateTriggerOnly(_model.Rule.Trigger,
            combination => _controller.CanUseHotkey(combination, _model.Rule.Id),
            _controller.Rules, _model.Rule);
        if (_triggerErrorText is not null)
        {
            _triggerErrorText.Text = result.Errors.FirstOrDefault() ?? "";
            AutomationProperties.SetName(_triggerErrorText,
                result.Errors.FirstOrDefault() ?? "");
        }
        SaveButton.IsEnabled = HasSelectedTrigger && result.IsValid;
        TestButton.IsEnabled = HasSelectedTrigger && result.IsValid;
        if (result.Errors.Count > 0)
        {
            StatusMessageText.Text = result.Errors[0];
        }
    }

    private FrameworkElement HotkeyEditor(JsonObject parameters)
    {
        DockPanel panel = new();
        TextBox textBox = new()
        {
            MinWidth = 120,
            Text = PrivacyMasker.GetString(parameters, "combination")
        };
        textBox.TextChanged += (_, _) =>
        {
            parameters["combination"] = textBox.Text;
            MarkDirty();
            RefreshTriggerValidation();
        };
        Button record = new() { Content = "錄製按鍵", Margin = new Thickness(8, 0, 0, 0) };
        record.Click += (_, _) =>
        {
            _recordingHotkey = true;
            textBox.Text = "請按下至少兩個修飾鍵＋一個主鍵…";
            textBox.Focus();
        };
        panel.Children.Add(textBox);
        panel.Children.Add(record);
        StackPanel wrapper = new()
        {
            Margin = new Thickness(0, 0, 0, 10),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        wrapper.Children.Add(new TextBlock
        {
            Text = "快捷鍵",
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 4)
        });
        wrapper.Children.Add(panel);
        return wrapper;
    }

    private PlusPanelTab SelectedPanelTab =>
        PanelTabs.SelectedItem is TabItem { Tag: string value } &&
        Enum.TryParse(value, true, out PlusPanelTab parsed)
            ? parsed
            : PlusPanelTab.Blocks;

    private void OpenPlusPanel(PlusPanelTab tab, BlockDropTarget target,
        FrameworkElement focusSource, bool panelOpenedByControlF)
    {
        _closingPanel = false;
        if (tab is not (PlusPanelTab.Templates or PlusPanelTab.Trigger) && !HasSelectedTrigger)
        {
            ShowValidationMessage("先選擇觸發器，再加入積木。", isError: true);
            focusSource.Focus();
            return;
        }

        _pendingInsertionTarget = target;
        _panelFocusSource = focusSource;
        _panelSelectedIndex = -1;
        PanelTargetText.Text = tab == PlusPanelTab.Trigger
            ? "選擇或更換觸發器"
            : InsertionDescription.For(_model.Rule, target);
        PanelSearchTextBox.Text = "";
        PanelSearchTextBox.ToolTip = tab switch
        {
            PlusPanelTab.Trigger => "搜尋觸發器（中文或英文）",
            PlusPanelTab.Templates => "搜尋範本",
            _ => "搜尋積木（中文或英文）"
        };
        TemplatesTab.IsEnabled = IsBlankCanvas;
        TemplatesTab.ToolTip = IsBlankCanvas
            ? "套用內建範本"
            : "範本只能套用在空白捷徑";
        SelectPanelTab(tab);
        BuildPanelContent();
        ModalLayer.Visibility = Visibility.Visible;
        ContentRoot.IsHitTestVisible = false;
        AnimatePlusPanelOpen();
        KeyboardNavigation.SetTabNavigation(PlusPanel, KeyboardNavigationMode.Cycle);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            PanelSearchTextBox.Focus();
            PanelSearchTextBox.SelectAll();
            if (_panelItemButtons.Count > 0)
            {
                SelectPanelItem(0);
            }
        }));
        _ = panelOpenedByControlF;
    }

    private void SelectPanelTab(PlusPanelTab tab)
    {
        _suppressPanelRefresh = true;
        PanelTabs.SelectedItem = tab switch
        {
            PlusPanelTab.Trigger => TriggerTab,
            PlusPanelTab.Templates => TemplatesTab,
            _ => BlocksTab
        };
        _suppressPanelRefresh = false;
    }

    private bool _suppressPanelRefresh;

    private void PanelTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressPanelRefresh || PanelItemsPanel is null || ModalLayer.Visibility != Visibility.Visible)
        {
            return;
        }
        PanelSearchTextBox.Text = "";
        BuildPanelContent();
        PanelSearchTextBox.Focus();
    }

    private void PanelSearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (ModalLayer is not null && ModalLayer.Visibility == Visibility.Visible)
        {
            BuildPanelContent();
        }
    }

    private void BuildPanelContent()
    {
        PanelItemsPanel.Children.Clear();
        _panelItemButtons.Clear();
        _panelSelectedIndex = -1;
        string query = PanelSearchTextBox.Text.Trim();
        switch (SelectedPanelTab)
        {
            case PlusPanelTab.Trigger:
                BuildTriggerPanel(query);
                break;
            case PlusPanelTab.Templates:
                BuildTemplatePanel(query);
                break;
            default:
                BuildBlockPanel(query);
                break;
        }

        bool empty = _panelItemButtons.Count == 0;
        PanelEmptyPanel.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        PanelListScroller.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        if (empty)
        {
            bool scriptsOff = SelectedPanelTab == PlusPanelTab.Blocks &&
                              !_controller.Settings.AllowScripts &&
                              M15DesignSystem.IsUnavailableMilestoneQuery(query) &&
                              (query.Contains("腳本", StringComparison.OrdinalIgnoreCase) ||
                               query.Contains("script", StringComparison.OrdinalIgnoreCase));
            PanelEmptyTitle.Text = scriptsOff
                ? "腳本積木未開啟"
                : $"找不到「{query}」";
            PanelEmptySuggestion.Text = scriptsOff
                ? "請到「設定 → 進階」開啟「允許腳本積木」；開啟後仍需逐條勾選同意。"
                : "可試：通知、資料夾、等待、重複、設定變數";
            ClearSearchButton.Visibility = scriptsOff ? Visibility.Collapsed : Visibility.Visible;
        }
        if (_panelItemButtons.Count > 0)
        {
            SelectPanelItem(0);
        }
    }

    private void BuildBlockPanel(string query)
    {
        foreach (string category in BlockCatalog.PlusPanelCategories)
        {
            IReadOnlyList<BlockCatalogItem> items = BlockCatalog.Search(query, category);
            if (items.Count == 0)
            {
                continue;
            }
            AddPanelCategory(category, items.Count);
            foreach (BlockCatalogItem item in items.Where(item => item.IsAvailable))
            {
                if (item.Type == RuleTypes.Script && !_controller.Settings.AllowScripts)
                {
                    continue;
                }
                AddPanelItem(item, item.Name,
                    M15DesignSystem.NormalizeEnglishSearchKey(item),
                    CategoryBrush(item.Category), CategoryTintBrush(item.Category),
                    item.Description);
            }
        }
    }

    private void BuildTriggerPanel(string query)
    {
        string[] filtered = RuleTypes.TriggerTypes.Where(type =>
        {
            string name = TriggerNames[type];
            return query.Length == 0 ||
                   name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                   type.Contains(query, StringComparison.OrdinalIgnoreCase);
        }).ToArray();
        AddPanelCategory("觸發器", filtered.Length);
        foreach (string type in filtered)
        {
            string name = TriggerNames[type];
            string english = type switch
            {
                RuleTypes.Usb => "usb",
                RuleTypes.Wifi => "wifi",
                RuleTypes.Time => "time",
                RuleTypes.App => "app",
                RuleTypes.Hotkey => "hotkey",
                _ => type
            };
            AddPanelItem(type, name, english,
                (Brush)FindResource("TriggerCategoryBrush"),
                (Brush)FindResource("TriggerCategoryTintBrush"),
                TriggerPanelDescription(type));
        }
    }

    private void BuildTemplatePanel(string query)
    {
        if (!IsBlankCanvas)
        {
            return;
        }
        AddPanelCategory("空白捷徑範本", TemplateFactory.All.Count);
        foreach (BuiltInTemplate template in TemplateFactory.All.Where(template =>
                     query.Length == 0 ||
                     template.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                     template.Description.Contains(query, StringComparison.OrdinalIgnoreCase)))
        {
            Grid content = new();
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
            content.ColumnDefinitions.Add(new ColumnDefinition());
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            content.Children.Add(new Border
            {
                Width = 26,
                Height = 26,
                CornerRadius = new CornerRadius(7),
                Background = (Brush)FindResource("TriggerCategoryTintBrush"),
                Child = LucideIcons.Create(LucideIcons.TemplateIcon(template.Icon), 15,
                    (Brush)FindResource("TriggerCategoryBrush"))
            });
            StackPanel copy = new()
            {
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 8, 0)
            };
            copy.Children.Add(new TextBlock
            {
                Text = template.Title,
                Style = (Style)FindResource("TextRuleStyle"),
                TextWrapping = TextWrapping.NoWrap,
                ToolTip = template.Title,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            copy.Children.Add(new TextBlock
            {
                Text = template.Description,
                FontSize = 12,
                Foreground = (Brush)FindResource("TextMutedBrush"),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(copy, 1);
            content.Children.Add(copy);
            TextBlock apply = new()
            {
                Text = "套用",
                FontSize = 12,
                Foreground = (Brush)FindResource("PrimaryBrush"),
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(apply, 2);
            content.Children.Add(apply);
            Button button = new()
            {
                Style = (Style)FindResource("ListRowButton"),
                Height = 72,
                MinWidth = 0,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(0, 1, 0, 1),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Content = content,
                Tag = template,
                ToolTip = template.Description
            };
            AutomationProperties.SetName(button, $"{template.Title}，範本");
            button.Click += TemplatePanelItem_Click;
            SetPanelItemIndex(button);
        }
    }

    private void AddPanelCategory(string category, int count)
    {
        Border header = new()
        {
            Height = 28,
            Background = (Brush)FindResource("SurfaceBrush"),
            Padding = new Thickness(8, 7, 8, 0)
        };
        DockPanel dock = new();
        TextBlock countText = new()
        {
            Text = count.ToString(),
            FontSize = 12,
            Foreground = (Brush)FindResource("TextMutedBrush"),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(countText, $"{category}搜尋結果 {count} 項");
        AutomationProperties.SetLiveSetting(countText, AutomationLiveSetting.Polite);
        dock.Children.Add(countText);
        dock.Children.Add(new TextBlock
        {
            Text = category,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("TextSecondaryBrush"),
            VerticalAlignment = VerticalAlignment.Center
        });
        header.Child = dock;
        PanelItemsPanel.Children.Add(header);
    }

    private void AddPanelItem(object tag, string name, string english, Brush accent, Brush tint,
        string description)
    {
        Button button = PanelItemButton(name, english, accent, tint, description, tag, 40);
        button.Click += (_, _) =>
        {
            if (button.Tag is string triggerType)
            {
                ActivateTriggerItem(triggerType);
            }
            else if (button.Tag is BlockCatalogItem item)
            {
                ActivateBlockItem(item);
            }
        };
        SetPanelItemIndex(button);
    }

    private Button PanelItemButton(string name, string english, Brush accent, Brush tint,
        string description, object tag, double height)
    {
        Grid content = new();
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        content.ColumnDefinitions.Add(new ColumnDefinition());
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Border tile = new()
        {
            Width = 26,
            Height = 26,
            CornerRadius = new CornerRadius(7),
            Background = tint,
            Child = LucideIcons.Create(tag switch
            {
                string triggerType => LucideIcons.TriggerIcon(triggerType),
                BlockCatalogItem catalogItem => LucideIcons.BlockIcon(catalogItem.Type),
                _ => "layout-template"
            }, tag is string ? 18 : 15, accent)
        };
        content.Children.Add(tile);
        TextBlock nameText = new()
        {
            Text = name,
            FontSize = 14,
            FontWeight = tag is string ? FontWeights.SemiBold : FontWeights.Medium,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Grid.SetColumn(nameText, 1);
        content.Children.Add(nameText);
        TextBlock englishText = new()
        {
            Text = english,
            FontFamily = new MediaFontFamily("Segoe UI"),
            FontSize = 12,
            Foreground = (Brush)FindResource("TextMutedBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0)
        };
        Grid.SetColumn(englishText, 2);
        content.Children.Add(englishText);
        Button button = new()
        {
            Style = (Style)FindResource("ListRowButton"),
            Height = height,
            MinWidth = 0,
            Padding = new Thickness(10, 0, 10, 0),
            Margin = new Thickness(0, 1, 0, 1),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Content = content,
            Tag = tag,
            ToolTip = description
        };
        AutomationProperties.SetName(button,
            tag is BlockCatalogItem item
                ? M15DesignSystem.PlusItemAutomationName(item)
                : $"{name}，{description}");
        PanelItemsPanel.Children.Add(button);
        return button;
    }

    private void SetPanelItemIndex(Button button)
    {
        int index = _panelItemButtons.Count;
        _panelItemButtons.Add(button);
        button.GotKeyboardFocus += (_, _) => SelectPanelItem(index);
    }

    private void SelectPanelItem(int index)
    {
        if (_panelItemButtons.Count == 0)
        {
            _panelSelectedIndex = -1;
            return;
        }
        _panelSelectedIndex = Math.Clamp(index, 0, _panelItemButtons.Count - 1);
        for (int itemIndex = 0; itemIndex < _panelItemButtons.Count; itemIndex++)
        {
            Button button = _panelItemButtons[itemIndex];
            button.Background = itemIndex == _panelSelectedIndex
                ? (Brush)FindResource("PrimaryTintBrush")
                : Brushes.Transparent;
        }
    }

    private void MovePanelSelection(int delta)
    {
        if (_panelItemButtons.Count == 0)
        {
            return;
        }
        int next = _panelSelectedIndex < 0
            ? 0
            : (_panelSelectedIndex + delta + _panelItemButtons.Count) % _panelItemButtons.Count;
        SelectPanelItem(next);
        _panelItemButtons[next].Focus();
        _panelItemButtons[next].BringIntoView();
    }

    private void ActivatePanelSelection()
    {
        if (_panelSelectedIndex < 0 || _panelSelectedIndex >= _panelItemButtons.Count)
        {
            return;
        }
        Button button = _panelItemButtons[_panelSelectedIndex];
        switch (button.Tag)
        {
            case BlockCatalogItem item:
                ActivateBlockItem(item);
                break;
            case string triggerType:
                ActivateTriggerItem(triggerType);
                break;
            case BuiltInTemplate template:
                ActivateTemplate(template);
                break;
        }
    }

    private void ActivateBlockItem(BlockCatalogItem item)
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
        if (!_model.InsertFromPalette(item.Type, _pendingInsertionTarget))
        {
            ShowValidationMessage(_model.LastError ?? "無法加入積木。", isError: true);
            return;
        }
        ClosePlusPanel();
        ShowToast($"已插入：{item.Name}（Ctrl+Z 可復原）");
        UpdateStatusBar();
        _model.SetInsertionTarget(BlockDropTarget.EndOfRoot(_model.Rule.Blocks.Count));
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(FocusSelected));
    }

    private void ActivateTriggerItem(string type)
    {
        ApplyTriggerType(type);
        ClosePlusPanel(TriggerRow);
        ShowToast($"觸發器已設定：{TriggerNames[type]}");
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => TriggerRow.Focus()));
    }

    private void TemplatePanelItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: BuiltInTemplate template })
        {
            ActivateTemplate(template);
        }
    }

    private void ActivateTemplate(BuiltInTemplate template)
    {
        if (!IsBlankCanvas)
        {
            ShowValidationMessage("範本只能套用在空白捷徑。", isError: true);
            return;
        }
        Rule applied = TemplateFactory.CloneTemplate(template.Key);
        if (_model.Rule.Name == "未命名捷徑")
        {
            _model.Rule.Name = template.Title;
            NameTextBox.Text = template.Title;
        }
        _showTriggerParameters = false;
        _model.ReplaceContent(applied.Trigger, applied.Blocks);
        BuildTriggerEditor();
        ClosePlusPanel(TriggerRow);
        ShowToast($"已套用範本：{template.Title}");
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => TriggerRow.Focus()));
    }

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        PanelSearchTextBox.Text = "";
        PanelSearchTextBox.Focus();
    }

    private void ShowToast(string message)
    {
        _toastTimer?.Stop();
        ToastText.Text = message;
        ToastHost.Visibility = Visibility.Visible;
        ToastHost.Opacity = 0;
        ToastHost.RenderTransform = new TranslateTransform(0, MotionPreferences.Reduced ? 0 : 8);
        MotionTimings timings = MotionPreferences.Timings;
        MotionPreferences.AnimateOpacity(ToastHost, 0, 1, timings.ToastIn);
        MotionPreferences.AnimateTranslate(ToastHost, 0, timings.ToastIn);
        _toastTimer = new DispatcherTimer { Interval = MotionPreferences.ToastDuration };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer?.Stop();
            void Hide()
            {
                ToastHost.Visibility = Visibility.Collapsed;
                ToastHost.Opacity = 1;
            }
            if (timings.ToastOut <= TimeSpan.Zero)
            {
                Hide();
                return;
            }
            MotionPreferences.AnimateOpacity(ToastHost, ToastHost.Opacity, 0, timings.ToastOut);
            MotionPreferences.AnimateTranslate(ToastHost, 8, timings.ToastOut);
            DispatcherTimer hideTimer = new() { Interval = timings.ToastOut };
            hideTimer.Tick += (_, _) =>
            {
                hideTimer.Stop();
                Hide();
            };
            hideTimer.Start();
        };
        _toastTimer.Start();
    }

    private void ClosePanel_Click(object sender, RoutedEventArgs e) => ClosePlusPanel();

    private void Scrim_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        ClosePlusPanel();
    }

    private void ClosePlusPanel(FrameworkElement? focusOverride = null)
    {
        if (ModalLayer.Visibility != Visibility.Visible || _closingPanel)
        {
            return;
        }
        FrameworkElement? focus = focusOverride ?? _panelFocusSource;
        void CompleteClose()
        {
            ModalLayer.Visibility = Visibility.Collapsed;
            PanelScrim.Opacity = 1;
            PlusPanel.Opacity = 1;
            PlusPanelScale.ScaleX = 1;
            PlusPanelScale.ScaleY = 1;
            ContentRoot.IsHitTestVisible = true;
            _pendingInsertionTarget = BlockDropTarget.EndOfRoot(_model.Rule.Blocks.Count);
            _closingPanel = false;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (focus is { IsVisible: true })
                {
                    focus.Focus();
                }
            }));
        }
        _closingPanel = true;
        MotionTimings timings = MotionPreferences.Timings;
        if (timings.PanelClose <= TimeSpan.Zero)
        {
            CompleteClose();
            return;
        }
        MotionPreferences.AnimateOpacity(PanelScrim, PanelScrim.Opacity, 0, timings.PanelClose);
        MotionPreferences.AnimateOpacity(PlusPanel, PlusPanel.Opacity, 0, timings.PanelClose);
        MotionPreferences.AnimateDouble(PlusPanelScale, ScaleTransform.ScaleXProperty,
            PlusPanelScale.ScaleX, 0.98, timings.PanelClose);
        MotionPreferences.AnimateDouble(PlusPanelScale, ScaleTransform.ScaleYProperty,
            PlusPanelScale.ScaleY, 0.98, timings.PanelClose);
        DispatcherTimer closeTimer = new() { Interval = timings.PanelClose };
        closeTimer.Tick += (_, _) =>
        {
            closeTimer.Stop();
            CompleteClose();
        };
        closeTimer.Start();
    }

    private void AnimatePlusPanelOpen()
    {
        MotionTimings timings = MotionPreferences.Timings;
        PanelScrim.Opacity = 0;
        PlusPanel.Opacity = 0;
        PlusPanelScale.ScaleX = 0.98;
        PlusPanelScale.ScaleY = 0.98;
        MotionPreferences.AnimateOpacity(PanelScrim, 0, 1, timings.PanelOpen);
        MotionPreferences.AnimateOpacity(PlusPanel, 0, 1, timings.PanelOpen);
        MotionPreferences.AnimateDouble(PlusPanelScale, ScaleTransform.ScaleXProperty,
            0.98, 1, timings.PanelOpen);
        MotionPreferences.AnimateDouble(PlusPanelScale, ScaleTransform.ScaleYProperty,
            0.98, 1, timings.PanelOpen);
    }

    private void RebuildCanvas()
    {
        CanvasRebuildCount++;
        _markers.Clear();
        _blockCards.Clear();
        _blockCardContexts.Clear();
        _containerOutlines.Clear();
        BlocksPanel.Children.Clear();
        BuildTriggerRow();
        BuildSequence(BlocksPanel, _model.Rule.Blocks,
            new BlockSequenceAddress(null, BlockSequenceKind.Root), 0);
        _addBlockButton = new Button
        {
            Content = "＋ 加入積木",
            Height = 36,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = Brushes.Transparent,
            BorderBrush = (Brush)FindResource("BorderStrongBrush"),
            BorderThickness = new Thickness(1),
            Foreground = (Brush)FindResource("TextSecondaryBrush"),
            Margin = new Thickness(0, 0, 0, 0),
            ToolTip = HasSelectedTrigger
                ? _model.BlockCount >= BlockEditorModel.MaximumBlocks
                    ? $"最多 {BlockEditorModel.MaximumBlocks} 塊，已無法再加入"
                    : "新增到最外層最後"
                : "先選擇觸發器",
            IsEnabled = HasSelectedTrigger && _model.BlockCount < BlockEditorModel.MaximumBlocks,
            Focusable = HasSelectedTrigger && _model.BlockCount < BlockEditorModel.MaximumBlocks,
            IsTabStop = HasSelectedTrigger && _model.BlockCount < BlockEditorModel.MaximumBlocks,
            Opacity = 1
        };
        ToolTipService.SetShowOnDisabled(_addBlockButton, true);
        AutomationProperties.SetName(_addBlockButton, HasSelectedTrigger
            ? _model.BlockCount >= BlockEditorModel.MaximumBlocks
                ? $"加入積木，停用，最多 {BlockEditorModel.MaximumBlocks} 塊"
                : "加入積木"
            : "加入積木，停用，先選擇觸發器");
        AutomationProperties.SetHelpText(_addBlockButton, HasSelectedTrigger
            ? _model.BlockCount >= BlockEditorModel.MaximumBlocks
                ? $"已達 {BlockEditorModel.MaximumBlocks} 塊上限；請先移除積木。"
                : "開啟新增積木面板，插入到最外層最後。"
            : "目前沒有觸發器。請先選擇觸發器，才會啟用加入積木。");
        AutomationProperties.SetAutomationId(_addBlockButton, "Editor.AddBlock");
        _addBlockButton.Click += AddBlockButton_Click;
        BlocksPanel.Children.Add(_addBlockButton);
        UpdateStatusBar();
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
    }

    private void UpdateEditorState()
    {
        bool hasTrigger = HasSelectedTrigger;
        BlankCanvasHintText.Visibility = hasTrigger ? Visibility.Collapsed : Visibility.Visible;
        TriggerParamsPanel.Visibility = hasTrigger && _showTriggerParameters
            ? Visibility.Visible
            : Visibility.Collapsed;
        if (_addBlockButton is not null)
        {
            bool enabled = hasTrigger && _model.BlockCount < BlockEditorModel.MaximumBlocks;
            _addBlockButton.IsEnabled = enabled;
            _addBlockButton.Focusable = enabled;
            _addBlockButton.IsTabStop = enabled;
            _addBlockButton.ToolTip = enabled
                ? "新增到最外層最後"
                : hasTrigger
                    ? $"最多 {BlockEditorModel.MaximumBlocks} 塊，已無法再加入"
                    : "先選擇觸發器";
            AutomationProperties.SetName(_addBlockButton, enabled
                ? "加入積木"
                : hasTrigger
                    ? $"加入積木，停用，最多 {BlockEditorModel.MaximumBlocks} 塊"
                    : "加入積木，停用，先選擇觸發器");
            AutomationProperties.SetHelpText(_addBlockButton, enabled
                ? "開啟新增積木面板，插入到最外層最後。"
                : hasTrigger
                    ? $"已達 {BlockEditorModel.MaximumBlocks} 塊上限；請先移除積木。"
                    : "目前沒有觸發器。請先選擇觸發器，才會啟用加入積木。");
        }
        bool validTrigger = HasSelectedTrigger && RuleValidator.ValidateTriggerOnly(
            _model.Rule.Trigger,
            combination => _controller.CanUseHotkey(combination, _model.Rule.Id),
            _controller.Rules, _model.Rule).IsValid;
        SaveButton.IsEnabled = validTrigger;
        TestButton.IsEnabled = validTrigger;
    }

    private void AddBlockButton_Click(object sender, RoutedEventArgs e)
    {
        if (!HasSelectedTrigger || _model.BlockCount >= BlockEditorModel.MaximumBlocks)
        {
            return;
        }
        BlockDropTarget target = BlockDropTarget.EndOfRoot(_model.Rule.Blocks.Count);
        _model.SetInsertionTarget(target);
        OpenPlusPanel(PlusPanelTab.Blocks, target,
            _addBlockButton as FrameworkElement ?? CanvasScroller,
            panelOpenedByControlF: false);
    }

    private void BuildTriggerRow()
    {
        TriggerRowContent.Children.Clear();
        _triggerChipButtons.Clear();
        TriggerRow.Height = M15DesignSystem.BlockRowHeight;
        TriggerRow.MinHeight = M15DesignSystem.BlockRowHeight;
        TriggerRow.MaxHeight = M15DesignSystem.BlockRowMaxHeight;
        Grid grid = new();
        grid.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = new GridLength(M15DesignSystem.BlockTwoLineIndent)
        });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = new GridLength(68)
        });
        Border tile = new()
        {
            Width = 26,
            Height = 26,
            CornerRadius = new CornerRadius(7),
            Background = (Brush)FindResource("TriggerCategoryTintBrush"),
            Child = LucideIcons.Create(HasSelectedTrigger
                ? LucideIcons.TriggerIcon(_model.Rule.Trigger.Type)
                : "plus", 18, (Brush)FindResource("TriggerCategoryBrush"))
        };
        grid.Children.Add(tile);

        AdaptiveChipPanel content = new()
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 4, 0),
            ClipToBounds = true
        };
        content.SizeChanged += (_, args) =>
        {
            if (args.NewSize.Width <= 0)
            {
                return;
            }
            content.Measure(new System.Windows.Size(args.NewSize.Width,
                double.PositiveInfinity));
            double targetHeight = content.DesiredSize.Height >=
                                  M15DesignSystem.BlockRowMaxHeight
                ? M15DesignSystem.BlockRowMaxHeight
                : M15DesignSystem.BlockRowHeight;
            if (!TriggerRow.Height.Equals(targetHeight))
            {
                TriggerRow.Height = targetHeight;
            }
        };
        if (HasSelectedTrigger)
        {
            content.Children.Add(new TextBlock
            {
                Text = TriggerNames.GetValueOrDefault(_model.Rule.Trigger.Type, "含新版觸發器"),
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap
            });
            int chipIndex = 0;
            foreach (string chipText in TriggerChips())
            {
                int currentChipIndex = chipIndex++;
                Button chip = new()
                {
                    Style = (Style)FindResource("ChipButton"),
                    Margin = new Thickness(8, 0, 0, 0),
                    Content = new TextBlock
                    {
                        Text = chipText,
                        FontSize = 12,
                        Foreground = (Brush)FindResource("TextSecondaryBrush"),
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
                AutomationProperties.SetName(chip,
                    $"觸發器參數：{chipText}，{(_showTriggerParameters ? "展開" : "收合")}");
                AutomationProperties.SetAutomationId(chip,
                    $"Editor.Trigger.Parameter.{currentChipIndex}");
                AutomationProperties.SetHelpText(chip, "按 Enter 或空白鍵開關參數面板");
                chip.Cursor = WpfCursors.Hand;
                chip.Click += (_, args) =>
                {
                    args.Handled = true;
                    _activeTriggerChipIndex = currentChipIndex;
                    SetTriggerParametersVisible(!_showTriggerParameters, currentChipIndex);
                };
                content.Children.Add(chip);
                _triggerChipButtons.Add(chip);
            }
        }
        else
        {
            content.Children.Add(new TextBlock
            {
                Text = "選擇觸發器",
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });
            content.Children.Add(new TextBlock
            {
                Text = "先選觸發器，再依序加入要做的事。",
                FontSize = 13,
                Foreground = (Brush)FindResource("TextMutedBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0)
            });
        }
        Grid.SetColumn(content, 1);
        grid.Children.Add(content);

        Grid changeContent = new();
        changeContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        changeContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        changeContent.Children.Add(new TextBlock
        {
            Text = HasSelectedTrigger ? "更改" : "選擇",
            FontSize = 12,
            Foreground = (Brush)FindResource("PrimaryBrush"),
            VerticalAlignment = VerticalAlignment.Center
        });
        WpfPath changeChevron = LucideIcons.Create("chevron-right", 12,
            (Brush)FindResource("PrimaryBrush"));
        changeChevron.Margin = new Thickness(2, 0, 0, 0);
        Grid.SetColumn(changeChevron, 1);
        changeContent.Children.Add(changeChevron);
        Button change = new()
        {
            Content = changeContent,
            Style = (Style)FindResource("TextLinkButton"),
            MinWidth = 0,
            Padding = new Thickness(4,0,4,0),
            ToolTip = "更換觸發器",
            Opacity = 1,
            Focusable = true,
            IsTabStop = true
        };
        AutomationProperties.SetName(change, "更換觸發器");
        AutomationProperties.SetAutomationId(change, "Editor.Trigger.Change");
        change.Click += (_, args) =>
        {
            args.Handled = true;
            OpenPlusPanel(PlusPanelTab.Trigger,
                BlockDropTarget.EndOfRoot(_model.Rule.Blocks.Count), change,
                panelOpenedByControlF: false);
        };
        Grid actions = new()
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        actions.Children.Add(change);
        Grid.SetColumn(actions, 2);
        grid.Children.Add(actions);
        TriggerRowContent.Children.Add(grid);
        AutomationProperties.SetName(TriggerRow, HasSelectedTrigger
            ? $"觸發器，{TriggerNames.GetValueOrDefault(_model.Rule.Trigger.Type, "含新版觸發器")}，" +
              $"{string.Join("，", TriggerChips())}，第 1 列"
            : "選擇觸發器");
    }

    private void TriggerRow_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is Button)
        {
            return;
        }
        if (_showTriggerParameters)
        {
            _showTriggerParameters = false;
            RebuildCanvas();
        }
        OpenPlusPanel(PlusPanelTab.Trigger,
            BlockDropTarget.EndOfRoot(_model.Rule.Blocks.Count), TriggerRow,
            panelOpenedByControlF: false);
        e.Handled = true;
    }

    private void MarkDirty()
    {
        if (_suppressDirty)
        {
            return;
        }
        _isDirty = true;
        UpdateStatusBar();
    }

    private void UpdateStatusBar()
    {
        if (SaveStateText is null || BlockCountText is null || StatusMessageText is null)
        {
            return;
        }
        SaveStateText.Text = _isDirty ? "尚未儲存" : "已儲存";
        SaveStateDot.Fill = (Brush)FindResource(_isDirty
            ? "WarningBrush"
            : "SuccessBrush");
        BlockCountText.Text =
            $"{_model.BlockCount} 塊 · " +
            $"{M15DesignSystem.LayerCount(_model.Rule.Blocks, _model.SelectedBlockId)} 層";
        StatusMessageText.Text = TriggerSummary();
    }

    private string TriggerSummary()
    {
        if (!HasSelectedTrigger)
        {
            return "觸發器：尚未選擇";
        }
        string parameters = string.Join(" · ", TriggerChips());
        return $"觸發器：{TriggerNames.GetValueOrDefault(_model.Rule.Trigger.Type, "含新版觸發器")} · {parameters}";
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
        DropTargetMarker marker = new()
        {
            Height = 4,
            Background = Brushes.Transparent,
            Tag = target,
            Margin = new Thickness(0, -2, 0, -2)
        };
        AutomationProperties.SetAutomationId(marker, DropTargetAutomationId(target));
        AutomationProperties.SetName(marker, $"拖放位置 {target.Index + 1}");
        Grid content = new();
        content.Children.Add(new WpfRectangle
        {
            Height = 0,
            Fill = Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Center
        });
        Border line = new()
        {
            Height = target.InsertionLineThickness,
            Background = (Brush)FindResource("AccentBrush"),
            CornerRadius = new CornerRadius(3),
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = InsertionMarkerVisibility(_dragActive, _dragTarget, target)
        };
        content.Children.Add(line);
        marker.Child = content;
        _markers.Add(new MarkerInfo(target, marker, line));
        return marker;
    }

    private ScrollableCard BuildBlockCard(StepDefinition block,
        BlockSequenceAddress address, int index, int depth)
    {
        bool selected = block.Id == _model.SelectedBlockId;
        bool hasError = _lastValidation?.Issues.Any(issue => issue.BlockId == block.Id) == true;
        bool expanded = _model.IsExpanded(block.Id);
        bool container = RuleTypes.ContainerTypes.Contains(block.Type);
        ScrollableCard card = new()
        {
            Background = (Brush)FindResource("SurfaceBrush"),
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(0),
            MinHeight = M15DesignSystem.BlockRowHeight,
            MaxHeight = expanded
                ? container ? double.PositiveInfinity : M15DesignSystem.BlockMaxHeight
                : M15DesignSystem.BlockRowMaxHeight,
            Margin = new Thickness(0, 0, 0, M15DesignSystem.BlockGap),
            Focusable = true,
            UseLayoutRounding = false,
            Tag = new BlockVisualTag(block, address, index)
        };
        AutomationProperties.SetName(card,
            M15DesignSystem.BlockAutomationName(block, index, depth, expanded));
        AutomationProperties.SetAutomationId(card, $"Block.{block.Id}");
        card.FocusRequested += (_, _) =>
        {
            LastFocusRequestedBlockId = block.Id;
            _model.Select(block.Id);
        };
        card.GotKeyboardFocus += (_, _) =>
        {
            _model.Select(block.Id);
        };

        Grid outer = new() { ClipToBounds = true };
        outer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
        outer.ColumnDefinitions.Add(new ColumnDefinition());
        outer.Children.Add(new Border
        {
            Width = 2,
            Background = depth > 0
                ? (Brush)FindResource("BorderStrongBrush")
                : Brushes.Transparent,
            Visibility = depth > 0 ? Visibility.Visible : Visibility.Collapsed
        });
        outer.Children.Add(new Border
        {
            Tag = "BlockCategoryStripe",
            Width = 4,
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = CategoryBrush(block.Type),
            CornerRadius = new CornerRadius(10, 0, 0, 10)
        });
        Grid.SetColumn(outer.Children[1], 1);
        System.Windows.Controls.Panel.SetZIndex(outer.Children[1], 9);

        StackPanel body = new();
        Grid.SetColumn(body, 2);
        Grid header = new()
        {
            MinHeight = M15DesignSystem.BlockRowHeight,
            MaxHeight = M15DesignSystem.BlockRowMaxHeight,
            Background = Brushes.Transparent,
            ToolTip = "在原位展開參數；不會另開視窗"
        };
        header.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = new GridLength(M15DesignSystem.BlockTwoLineIndent)
        });
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = new GridLength(M15DesignSystem.BlockActionReserve)
        });

        Button handle = new()
        {
            Content = LucideIcons.Create("grip-vertical", 13,
                (Brush)FindResource("TextMutedBrush")),
            Style = (Style)FindResource("IconButton"),
            Width = 20,
            Height = 40,
            MinWidth = 20,
            Padding = new Thickness(0),
            Opacity = 0,
            ToolTip = "拖曳積木"
        };
        handle.HorizontalAlignment = HorizontalAlignment.Left;
        handle.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(handle, $"拖曳 {BlockCatalog.Find(block.Type)?.Name}");
        AutomationProperties.SetAutomationId(handle, $"Block.{block.Id}.Grip");
        AutomationProperties.SetHelpText(handle, "拖曳，或使用 Alt+上/下與 Ctrl+上/下移動");
        handle.PreviewMouseLeftButtonDown += (_, args) => BeginDrag(handle, block.Id, args);
        header.Children.Add(handle);

        Border icon = new()
        {
            Width = 26,
            Height = 26,
            CornerRadius = new CornerRadius(7),
            Background = CategoryTintBrush(block.Type),
            VerticalAlignment = VerticalAlignment.Center,
            Child = LucideIcons.Create(LucideIcons.BlockIcon(block.Type), 15,
                CategoryBrush(block.Type))
        };
        icon.HorizontalAlignment = HorizontalAlignment.Right;
        icon.Margin = new Thickness(0, 0, 6, 0);
        Grid.SetColumn(icon, 0);
        header.Children.Add(icon);

        AdaptiveChipPanel titleArea = new()
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 4, 0),
            ClipToBounds = true
        };
        titleArea.EnableOverflowIndicator();
        TextBlock typeName = new()
        {
            Text = BlockCatalog.Find(block.Type)?.Name ?? block.Type,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap
        };
        AutomationProperties.SetName(typeName, typeName.Text);
        AutomationProperties.SetHelpText(typeName, typeName.Text);
        typeName.ToolTip = typeName.Text;
        titleArea.Children.Add(typeName);
        if (hasError)
        {
            Border warning = ParameterChip("!");
            if (warning.Child is Border visual)
            {
                visual.Background = (Brush)FindResource("DangerTintBrush");
                visual.BorderBrush = (Brush)FindResource("DangerBrush");
            }
            warning.ToolTip = "這個積木有驗證錯誤";
            AutomationProperties.SetName(warning, "積木錯誤");
            titleArea.Children.Add(warning);
        }
        if (!expanded)
        {
            IReadOnlyList<string> chips = ParameterChips(block);
            foreach (string text in chips)
            {
                Border chip = ParameterChip(text);
                chip.MouseLeftButtonUp += (_, args) =>
                {
                    args.Handled = true;
                    _model.SetExpanded(block.Id, true);
                    Dispatcher.BeginInvoke(DispatcherPriority.Input,
                        new Action(FocusSelected));
                };
                titleArea.Children.Add(chip);
            }
            if (container)
            {
                titleArea.Children.Add(ParameterChip(
                    $"{M15DesignSystem.ChildCount(block)} 個積木"));
            }
        }
        Grid.SetColumn(titleArea, 1);
        header.Children.Add(titleArea);

        Canvas actions = new()
        {
            Width = M15DesignSystem.BlockActionReserve,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Height = M15DesignSystem.BlockRowHeight
        };
        Button plus = new()
        {
            Content = LucideIcons.Create("plus", 14,
                (Brush)FindResource("TextSecondaryBrush")),
            Style = (Style)FindResource("MiniIconButton"),
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Opacity = 0,
            ToolTip = "在此積木後插入"
        };
        AutomationProperties.SetName(plus, $"{typeName.Text}後插入積木");
        AutomationProperties.SetAutomationId(plus, $"Block.{block.Id}.Add");
        plus.Click += (_, args) =>
        {
            args.Handled = true;
            BlockDropTarget target = InsertionDescription.After(_model.Rule, block);
            _model.SetInsertionTarget(target);
            OpenPlusPanel(PlusPanelTab.Blocks, target, plus, panelOpenedByControlF: false);
        };
        Canvas.SetLeft(plus, 0);
        Canvas.SetTop(plus, (M15DesignSystem.BlockRowHeight -
                            M15DesignSystem.MinimumHitTarget) / 2);
        actions.Children.Add(plus);

        Button more = new()
        {
            Content = LucideIcons.Create("ellipsis", 14,
                (Brush)FindResource("TextSecondaryBrush")),
            Style = (Style)FindResource("MiniIconButton"),
            HorizontalContentAlignment = HorizontalAlignment.Right,
            Opacity = 0,
            ToolTip = "更多積木操作"
        };
        AutomationProperties.SetName(more, $"{typeName.Text}更多操作");
        AutomationProperties.SetAutomationId(more, $"Block.{block.Id}.More");
        ContextMenu menu = new();
        MenuItem up = new() { Header = "上移", IsEnabled = index > 0 };
        up.Click += (_, _) =>
        {
            _model.Select(block.Id);
            _model.MoveSelection(-1);
        };
        MenuItem down = new()
        {
            Header = "下移",
            IsEnabled = index < SequenceCount(address) - 1
        };
        down.Click += (_, _) =>
        {
            _model.Select(block.Id);
            _model.MoveSelection(1);
        };
        MenuItem duplicate = new() { Header = "複製" };
        duplicate.Click += (_, _) =>
        {
            _model.Select(block.Id);
            _model.DuplicateSelected();
        };
        MenuItem delete = new() { Header = "刪除" };
        delete.Click += (_, _) =>
        {
            _model.Select(block.Id);
            _model.DeleteSelected();
        };
        menu.Items.Add(up);
        menu.Items.Add(down);
        menu.Items.Add(duplicate);
        menu.Items.Add(delete);
        more.ContextMenu = menu;
        more.Click += (_, _) =>
        {
            menu.PlacementTarget = more;
            menu.IsOpen = true;
        };
        Canvas.SetLeft(more, M15DesignSystem.BlockActionReserve -
                            M15DesignSystem.MinimumHitTarget);
        Canvas.SetTop(more, (M15DesignSystem.BlockRowHeight -
                             M15DesignSystem.MinimumHitTarget) / 2);
        actions.Children.Add(more);
        Grid.SetColumn(actions, 2);
        header.Children.Add(actions);

        header.MouseLeftButtonUp += (_, args) =>
        {
            if (args.OriginalSource is Button)
            {
                return;
            }
            _model.ToggleAndSelect(block.Id);
            args.Handled = true;
        };
        body.Children.Add(header);

        if (expanded)
        {
            body.Children.Add(BuildExpandedContent(block, depth, typeName));
        }

        void ShowActions()
        {
            handle.Opacity = 1;
            plus.Opacity = 1;
            more.Opacity = 1;
            if (!_dragActive)
            {
                card.Background = (Brush)FindResource("BlockHoverBackgroundBrush");
            }
        }

        void HideActions()
        {
            handle.Opacity = 0;
            plus.Opacity = 0;
            more.Opacity = 0;
            if (!_dragActive)
            {
                card.Background = (Brush)FindResource("SurfaceBrush");
            }
        }

        card.MouseEnter += (_, _) => ShowActions();
        card.MouseLeave += (_, _) =>
        {
            if (!card.IsKeyboardFocusWithin)
            {
                HideActions();
            }
        };
        card.GotKeyboardFocus += (_, _) => ShowActions();
        card.LostKeyboardFocus += (_, _) =>
        {
            if (!card.IsMouseOver)
            {
                HideActions();
            }
        };
        HideActions();
        card.PreviewMouseLeftButtonDown += (_, args) =>
        {
            card.Background = (Brush)FindResource("BlockPressedBackgroundBrush");
            if (!InteractiveBlockDescendant(args.OriginalSource as DependencyObject, card))
            {
                card.RequestFocus();
            }
        };
        card.PreviewMouseLeftButtonUp += (_, _) =>
            card.Background = (Brush)FindResource(card.IsMouseOver
                ? "BlockHoverBackgroundBrush"
                : "SurfaceBrush");
        card.InvokeRequested += (_, _) =>
            QueueBlockExpansion(block.Id);

        if (container && !expanded)
        {
            header.ToolTip =
                $"{BuildSummary(block)}・{M15DesignSystem.ChildCount(block)} 個積木";
        }

        outer.Children.Add(body);
        if (container)
        {
            WpfRectangle outline = new()
            {
                Stroke = (Brush)FindResource("PrimaryBrush"),
                StrokeThickness = 2,
                StrokeDashArray = new DoubleCollection([2, 2]),
                Fill = new SolidColorBrush(MediaColor.FromArgb(10, 37, 99, 235)),
                Opacity = 1,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false,
                RadiusX = 10,
                RadiusY = 10
            };
            System.Windows.Controls.Panel.SetZIndex(outline, 10);
            outer.Children.Add(outline);
            _containerOutlines[block.Id] = outline;
        }
        BlockSelectionOutline selectionOutline = new()
        {
            Stroke = hasError
                ? (Brush)FindResource("DangerBrush")
                : selected ? (Brush)FindResource("PrimaryBrush") : (Brush)FindResource("BorderBrush"),
            StrokeThickness = hasError || selected ? 2 : 1,
            Radius = 10,
            Tag = "BlockCardOutline"
        };
        System.Windows.Controls.Panel.SetZIndex(selectionOutline, 11);
        _blockCardOutlines[block.Id] = selectionOutline;
        Grid cardHost = new();
        cardHost.Children.Add(outer);
        cardHost.Children.Add(selectionOutline);
        card.Child = cardHost;
        _blockCards[block.Id] = card;
        _blockCardContexts[block.Id] =
            new BlockCardContext(address, index, depth, body, typeName);
        return card;
    }

    private Border BuildExpandedContent(StepDefinition block, int depth, TextBlock summary)
    {
        bool container = RuleTypes.ContainerTypes.Contains(block.Type);
        Border parametersBorder = new()
        {
            BorderBrush = (Brush)FindResource("BorderSoftBrush"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(12),
            Background = (Brush)FindResource("SurfaceAltBrush"),
            MaxHeight = container ? double.PositiveInfinity : M15DesignSystem.BlockMaxHeight,
            Margin = new Thickness(-(2 + 3), 0, 0, 0)
        };
        StackPanel parameters = new();
        BuildParameters(parameters, block, summary);
        ScrollViewer parameterScroller = new()
        {
            MaxHeight = M15DesignSystem.ParamsMaxHeight,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = parameters
        };
        StackPanel parameterContent = new();
        parameterContent.Children.Add(parameterScroller);
        if (container)
        {
            BuildChildren(parameterContent, block, depth);
        }
        parametersBorder.Child = parameterContent;
        return parametersBorder;
    }

    private Border ParameterChip(string text) => new()
    {
        Tag = "BlockParameterChip",
        Height = M15DesignSystem.MinimumHitTarget,
        MinWidth = M15DesignSystem.MinimumHitTarget,
        MaxWidth = M15DesignSystem.ChipMaxWidth,
        Padding = new Thickness(0),
        Margin = new Thickness(0),
        Background = Brushes.Transparent,
        BorderBrush = Brushes.Transparent,
        BorderThickness = new Thickness(0),
        VerticalAlignment = VerticalAlignment.Center,
        ToolTip = text,
        Child = new Border
        {
            Tag = "BlockParameterChipVisual",
            Height = M15DesignSystem.ChipHeight,
            MaxWidth = M15DesignSystem.ChipMaxWidth,
            Padding = new Thickness(6, 0, 6, 0),
            CornerRadius = new CornerRadius(6),
            Background = (Brush)FindResource("SurfaceSunkenBrush"),
            BorderBrush = (Brush)FindResource("BorderSoftBrush"),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = text,
                FontSize = 12,
                Foreground = (Brush)FindResource("TextSecondaryBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap,
                MaxWidth = M15DesignSystem.ChipMaxWidth - 14
            }
        }
    };

    private void BuildChildren(StackPanel body, StepDefinition block, int depth)
    {
        switch (block.Type)
        {
            case RuleTypes.Repeat:
            case RuleTypes.ForEach:
                body.Children.Add(BuildChildArea("子序列", block, BlockSequenceKind.Body,
                    -1, depth + 1));
                break;
            case RuleTypes.If:
                body.Children.Add(BuildChildArea("若", block, BlockSequenceKind.Then,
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
                    body.Children.Add(BuildChildArea($"選項 {index + 1}", block,
                        BlockSequenceKind.MenuBranch, index, depth + 1));
                }
                break;
        }
    }

    private Border BuildChildArea(string label, StepDefinition block, BlockSequenceKind kind,
        int branchIndex, int depth)
    {
        BlockSequenceAddress address = new(block.Id, kind, branchIndex);
        IReadOnlyList<StepDefinition>? sequence = SequenceFor(block, kind, branchIndex);
        Grid outer = new() { Tag = address, MinHeight = 34 };
        StackPanel content = new()
        {
            Margin = new Thickness(depth == 1 ? 6 : 4, 6, 0, 0)
        };
        content.Children.Add(new Border
        {
            Height = 24,
            HorizontalAlignment = HorizontalAlignment.Left,
            CornerRadius = new CornerRadius(999),
            Background = (Brush)FindResource("SurfaceBrush"),
            Padding = new Thickness(9, 0, 9, 0),
            Child = new TextBlock
            {
                Text = label,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = CategoryBrush(block.Type),
                VerticalAlignment = VerticalAlignment.Center
            }
        });
        StackPanel childPanel = new() { Margin = new Thickness(0, 4, 0, 0) };
        if (sequence is not null)
        {
            BuildSequence(childPanel, sequence, address, depth);
        }
        Button add = new()
        {
            Content = "＋ 加入積木",
            Height = 32,
            MinWidth = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = Brushes.Transparent,
            BorderBrush = (Brush)FindResource("BorderStrongBrush"),
            BorderThickness = new Thickness(1),
            Foreground = (Brush)FindResource("TextSecondaryBrush"),
            ToolTip = "插入到此分支最後"
        };
        AutomationProperties.SetName(add, $"{label}分支加入積木");
        AutomationProperties.SetAutomationId(add,
            $"Block.{block.Id}.{kind}.Add");
        add.Click += (_, _) =>
        {
            BlockDropTarget target = new(address, sequence?.Count ?? 0);
            _model.SetInsertionTarget(target);
            OpenPlusPanel(PlusPanelTab.Blocks, target, add,
                panelOpenedByControlF: false);
        };
        childPanel.Children.Add(add);
        content.Children.Add(childPanel);
        outer.Children.Add(content);
        DropTargetMarker bodyMarker = new()
        {
            Child = outer,
            Tag = address,
            Background = Brushes.Transparent,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 4, 0, 0),
            MinHeight = 34
        };
        AutomationProperties.SetAutomationId(bodyMarker, SequenceAutomationId(address));
        AutomationProperties.SetName(bodyMarker, label);
        return bodyMarker;
    }

    private void BuildParameters(StackPanel panel, StepDefinition block, TextBlock summary)
    {
        void Changed()
        {
            summary.Text = BuildSummary(block);
            AutomationProperties.SetName(summary, $"參數摘要：{BuildSummary(block)}");
            MarkDirty();
            _lastValidation = null;
            ClearValidationVisuals();
        }

        void ChangedAndRebuild()
        {
            Changed();
            _model.Select(block.Id);
            RebuildCanvas();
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
                panel.Children.Add(BlockCombo(block, "sound", "聲音",
                    [("default", "預設")], Changed));
                panel.Children.Add(BlockValueField(block, "title", "通知標題", Changed, 420));
                panel.Children.Add(BlockValueField(block, "body", "通知內容", Changed, 520,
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
                panel.Children.Add(BlockValueField(block, "content", "內容（UTF-8 無 BOM）",
                    Changed, 520, multiline: true));
                panel.Children.Add(BlockCombo(block, "mode", "模式",
                    [("append", "附加"), ("overwrite", "覆寫（先確認）")], Changed));
                panel.Children.Add(BlockCheck(block, "createDirectory", "自動建立上層資料夾", Changed));
                break;
            case RuleTypes.Clipboard:
                panel.Children.Add(BlockCombo(block, "mode", "模式",
                    [("read", "讀取"), ("write", "寫入")], Changed));
                panel.Children.Add(BlockValueField(block, "content", "寫入內容（不進日誌）",
                    Changed, 520, multiline: true));
                break;
            case RuleTypes.PlaySound:
                panel.Children.Add(BlockCombo(block, "sound", "音效",
                    [("default", "預設"), ("information", "提示"), ("warning", "警告"),
                        ("error", "錯誤"), ("file", ".wav 檔案")], Changed));
                panel.Children.Add(BlockField(panel, block, "path", "WAV 路徑", Changed, 520));
                break;
            case RuleTypes.Dialog:
                panel.Children.Add(BlockValueField(block, "title", "標題", Changed, 420));
                panel.Children.Add(BlockValueField(block, "body", "內容", Changed, 520,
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
                panel.Children.Add(BlockValueField(block, "items",
                    "清單（JSON 陣列、每行一項，或上一步輸出）", Changed, 520, multiline: true));
                break;
            case RuleTypes.If:
                BuildIfParameters(panel, block, Changed);
                break;
            case RuleTypes.Menu:
                BuildMenuParameters(panel, block, Changed);
                break;
            case RuleTypes.SetVar:
                panel.Children.Add(BlockField(panel, block, "name", "變數名稱（中英數字與底線）",
                    Changed, 240));
                panel.Children.Add(BlockValueField(block, "value", "值", Changed, 420));
                panel.Children.Add(InlineNote("變數只在這一輪執行內有效；重啟後續跑不會保留。"));
                break;
            case RuleTypes.Text:
                BuildTextParts(panel, block, Changed);
                break;
            case RuleTypes.Number:
                panel.Children.Add(BlockValueField(block, "value", "數值", Changed, 200));
                break;
            case RuleTypes.List:
                panel.Children.Add(BlockValueField(block, "items", "清單（每行一項或 JSON 陣列）",
                    Changed, 520, multiline: true));
                break;
            case RuleTypes.Dictionary:
                panel.Children.Add(BlockValueField(block, "json", "JSON 物件", Changed, 520,
                    multiline: true));
                break;
            case RuleTypes.GetItem:
                panel.Children.Add(BlockValueField(block, "list", "清單", Changed, 520));
                panel.Children.Add(BlockValueField(block, "index",
                    "索引（1 起算，負數從尾端）", Changed, 180));
                break;
            case RuleTypes.Count:
                panel.Children.Add(BlockValueField(block, "list", "清單", Changed, 520));
                break;
            case RuleTypes.GetKey:
                panel.Children.Add(BlockValueField(block, "dictionary", "字典", Changed, 520));
                panel.Children.Add(BlockValueField(block, "key", "鍵", Changed, 240));
                break;
            case RuleTypes.ParseJson:
                panel.Children.Add(BlockValueField(block, "text", "JSON 文字", Changed, 520,
                    multiline: true));
                break;
            case RuleTypes.RegexBlock:
            {
                panel.Children.Add(BlockValueField(block, "text", "文字", Changed, 520));
                panel.Children.Add(BlockValueField(block, "pattern", "樣式", Changed, 420));
                string regexMode = Get(block.Params, "mode");
                panel.Children.Add(BlockCombo(block, "mode", "模式",
                    [("first", "第一個符合"), ("all", "全部符合"), ("replace", "取代")],
                    ChangedAndRebuild));
                if (regexMode == "replace")
                {
                    panel.Children.Add(BlockValueField(block, "replacement", "取代文字",
                        Changed, 420));
                }
                break;
            }
            case RuleTypes.StringOp:
            {
                string stringMode = Get(block.Params, "mode");
                panel.Children.Add(BlockCombo(block, "mode", "操作",
                    [
                        ("join", "合併"), ("split", "分割"), ("replace", "取代"),
                        ("trim", "修剪"), ("case", "大小寫"), ("length", "長度"),
                        ("substring", "子字串")
                    ], ChangedAndRebuild));
                switch (stringMode)
                {
                    case "join":
                        panel.Children.Add(BlockValueField(block, "list", "清單", Changed, 520));
                        panel.Children.Add(BlockValueField(block, "separator", "分隔字串",
                            Changed, 240));
                        break;
                    case "split":
                        panel.Children.Add(BlockValueField(block, "text", "文字", Changed, 520,
                            multiline: true));
                        panel.Children.Add(BlockValueField(block, "separator", "分隔字串",
                            Changed, 240));
                        break;
                    case "replace":
                        panel.Children.Add(BlockValueField(block, "text", "文字", Changed, 520,
                            multiline: true));
                        panel.Children.Add(BlockValueField(block, "find", "尋找", Changed, 300));
                        panel.Children.Add(BlockValueField(block, "replacement", "取代為",
                            Changed, 300));
                        break;
                    case "case":
                        panel.Children.Add(BlockValueField(block, "text", "文字", Changed, 520,
                            multiline: true));
                        panel.Children.Add(BlockCombo(block, "casing", "大小寫",
                            [("upper", "大寫"), ("lower", "小寫")], Changed));
                        break;
                    case "substring":
                        panel.Children.Add(BlockValueField(block, "text", "文字", Changed, 520,
                            multiline: true));
                        panel.Children.Add(BlockValueField(block, "start",
                            "起點（1 起算）", Changed, 180));
                        panel.Children.Add(BlockValueField(block, "length",
                            "長度（選填）", Changed, 180));
                        break;
                    default:
                        panel.Children.Add(BlockValueField(block, "text", "文字", Changed, 520,
                            multiline: true));
                        break;
                }
                break;
            }
            case RuleTypes.Script:
                panel.Children.Add(InlineNote(
                    "腳本以目前使用者權限執行，不會跳 UAC；每次執行都寫完整日誌，無法關閉。"));
                panel.Children.Add(BlockCombo(block, "language", "類型",
                    [("powershell", "PowerShell"), ("cmd", "cmd")], Changed));
                panel.Children.Add(BlockField(panel, block, "script", "腳本內容", Changed, 520,
                    multiline: true));
                panel.Children.Add(BlockField(panel, block, "timeoutSeconds", "逾時秒數 15–600",
                    Changed, 140));
                panel.Children.Add(BlockField(panel, block, "workingDir", "工作目錄（選填）",
                    Changed, 520));
                {
                    CheckBox consent = new()
                    {
                        Content = "此捷徑包含腳本，我已了解它可以用我的權限做任何事",
                        IsChecked = _model.Rule.ScriptConsent,
                        IsEnabled = _controller.Settings.AllowScripts,
                        Margin = new Thickness(0, 4, 0, 6)
                    };
                    AutomationProperties.SetName(consent,
                        "此捷徑包含腳本，我已了解它可以用我的權限做任何事");
                    consent.Checked += (_, _) =>
                    {
                        _model.Rule.ScriptConsent = true;
                        MarkDirty();
                    };
                    consent.Unchecked += (_, _) =>
                    {
                        _model.Rule.ScriptConsent = false;
                        MarkDirty();
                    };
                    panel.Children.Add(consent);
                    if (!_controller.Settings.AllowScripts)
                    {
                        panel.Children.Add(InlineNote(
                            "腳本積木未開啟：請到「設定 → 進階」開啟，否則無法儲存。"));
                    }
                }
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

    /// <summary>v1.3: condition sides accept literal text or any value expression (incl. trigger outputs).</summary>
    private FrameworkElement ConditionValueBox(StepDefinition block, JsonObject condition,
        string key, Action changed)
    {
        TextBox textBox = SmallTextBox(ValueLabel(condition[key]));
        textBox.TextChanged += (_, _) =>
        {
            if (textBox.Text != ValueLabel(condition[key]))
            {
                condition[key] = textBox.Text;
                changed();
            }
        };
        Button insert = new()
        {
            Content = "▾",
            Width = 22,
            Height = 22,
            Padding = new Thickness(0),
            Margin = new Thickness(2, 0, 0, 0),
            ToolTip = "插入變數、上一步輸出或觸發器輸出"
        };
        AutomationProperties.SetName(insert, $"條件 {key}：插入值");
        insert.Click += (_, _) => ShowValueMenu(insert,
            value => condition[key] = value?.DeepClone(), changed, () =>
            {
                _model.Select(block.Id);
                RebuildCanvas();
            });
        StackPanel wrapper = new()
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 2, 0)
        };
        wrapper.Children.Add(textBox);
        wrapper.Children.Add(insert);
        return wrapper;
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
            FrameworkElement left = ConditionValueBox(block, condition, "left", changed);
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
            FrameworkElement right = ConditionValueBox(block, condition, "right", changed);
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
        bool multilineField = multiline ||
            key is "path" or "workingDir" or "source" or "destination";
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
            AcceptsReturn = multilineField,
            TextWrapping = multilineField ? TextWrapping.Wrap : TextWrapping.NoWrap,
            Height = multilineField ? double.NaN : M15DesignSystem.FieldHeight,
            MinHeight = M15DesignSystem.FieldHeight,
            MaxHeight = multilineField
                ? M15DesignSystem.FieldMaxHeight
                : M15DesignSystem.FieldHeight,
            VerticalScrollBarVisibility = multilineField
                ? ScrollBarVisibility.Auto
                : ScrollBarVisibility.Hidden,
            VerticalContentAlignment = multilineField
                ? VerticalAlignment.Top
                : VerticalAlignment.Center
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

    private FrameworkElement BlockValueField(StepDefinition block, string key, string label,
        Action changed, double width, bool multiline = false) =>
        ValueEditor(() => block.Params[key], value => block.Params[key] = value, label, changed,
            () =>
            {
                _model.Select(block.Id);
                RebuildCanvas();
            }, width, multiline);

    /// <summary>
    /// Literal text box or an expression chip (variable / magic variable) with a
    /// menu to switch. DESIGN §21.4.2: the three value forms are literal,
    /// variable and magic variable; no free-form interpolation.
    /// </summary>
    private FrameworkElement ValueEditor(Func<JsonNode?> get, Action<JsonNode?> set, string label,
        Action changed, Action rebuild, double width, bool multiline = false, Action? remove = null)
    {
        StackPanel wrapper = new() { Margin = new Thickness(0, 0, 0, 6) };
        wrapper.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 12,
            Foreground = (Brush)FindResource("MutedBrush"),
            Margin = new Thickness(0, 0, 0, 2)
        });
        StackPanel row = new() { Orientation = Orientation.Horizontal };
        JsonNode? current = get();
        if (ValueExpression.IsExpression(current))
        {
            Border chip = new()
            {
                Background = new SolidColorBrush(MediaColor.FromRgb(230, 245, 248)),
                BorderBrush = new SolidColorBrush(MediaColor.FromRgb(14, 116, 144)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 3, 8, 3),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = ValueLabel(current),
                    FontSize = 13,
                    Foreground = new SolidColorBrush(MediaColor.FromRgb(14, 116, 144))
                }
            };
            AutomationProperties.SetName(chip, $"{label}：{ValueLabel(current)}");
            row.Children.Add(chip);
            Button back = new()
            {
                Content = "改回字面值",
                Margin = new Thickness(6, 0, 0, 0)
            };
            back.Click += (_, _) =>
            {
                set("");
                changed();
                rebuild();
            };
            row.Children.Add(back);
        }
        else
        {
            bool multilineField = multiline;
            TextBox textBox = new()
            {
                Text = ValueLabel(current),
                Width = width,
                HorizontalAlignment = HorizontalAlignment.Left,
                AcceptsReturn = multilineField,
                TextWrapping = multilineField ? TextWrapping.Wrap : TextWrapping.NoWrap,
                Height = multilineField ? double.NaN : M15DesignSystem.FieldHeight,
                MinHeight = M15DesignSystem.FieldHeight,
                MaxHeight = multilineField
                    ? M15DesignSystem.FieldMaxHeight
                    : M15DesignSystem.FieldHeight,
                VerticalScrollBarVisibility = multilineField
                    ? ScrollBarVisibility.Auto
                    : ScrollBarVisibility.Hidden,
                VerticalContentAlignment = multilineField
                    ? VerticalAlignment.Top
                    : VerticalAlignment.Center
            };
            AutomationProperties.SetName(textBox, label);
            textBox.TextChanged += (_, _) =>
            {
                set(textBox.Text);
                changed();
            };
            textBox.GotFocus += (_, _) => _activeValueInserter = expression =>
            {
                set(expression);
                changed();
                rebuild();
            };
            row.Children.Add(textBox);
            Button insert = new()
            {
                Content = "插入變數 ▾",
                Margin = new Thickness(6, 0, 0, 0),
                Padding = new Thickness(8, 0, 8, 0),
                MinHeight = M15DesignSystem.FieldHeight
            };
            AutomationProperties.SetName(insert, $"{label}：插入變數");
            insert.Click += (_, _) => ShowValueMenu(insert, set, changed, rebuild);
            row.Children.Add(insert);
        }
        if (remove is not null)
        {
            Button removeButton = new()
            {
                Content = "－",
                Margin = new Thickness(6, 0, 0, 0),
                Padding = new Thickness(8, 0, 8, 0),
                MinHeight = M15DesignSystem.FieldHeight
            };
            AutomationProperties.SetName(removeButton, $"{label}：移除");
            removeButton.Click += (_, _) => remove();
            row.Children.Add(removeButton);
        }
        wrapper.Children.Add(row);
        return wrapper;
    }

    private void ShowValueMenu(FrameworkElement source, Action<JsonNode?> set, Action changed,
        Action rebuild)
    {
        ContextMenu menu = new();
        menu.Items.Add(new MenuItem { Header = "魔法變數", IsEnabled = false });
        AddValueMenuItem(menu, "上一步輸出", new JsonObject { ["magic"] = "previousOutput" }, set,
            changed, rebuild);
        AddValueMenuItem(menu, "目前項目", new JsonObject { ["magic"] = "item" }, set, changed,
            rebuild);
        AddValueMenuItem(menu, "目前索引", new JsonObject { ["magic"] = "index" }, set, changed,
            rebuild);
        AddValueMenuItem(menu, "選單選項", new JsonObject { ["magic"] = "menuChoice" }, set,
            changed, rebuild);
        AddValueMenuItem(menu, "目前時間（ISO 8601）", new JsonObject { ["magic"] = "now" }, set,
            changed, rebuild);
        AddValueMenuItem(menu, "目前時間（HH:mm）",
            new JsonObject { ["magic"] = "now", ["format"] = "time" }, set, changed, rebuild);

        IReadOnlyList<string> names = CollectVariableNames();
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "變數", IsEnabled = false });
        if (names.Count == 0)
        {
            menu.Items.Add(new MenuItem
            {
                Header = "先用「設定變數」建立變數",
                IsEnabled = false
            });
        }
        foreach (string name in names)
        {
            AddValueMenuItem(menu, name, new JsonObject { ["variable"] = name }, set, changed,
                rebuild);
        }

        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "觸發器輸出", IsEnabled = false });
        string triggerType = _model.Rule.Trigger.Type;
        IReadOnlyList<TriggerOutputDescriptor> outputs = TriggerOutputCatalog.For(triggerType);
        if (string.IsNullOrWhiteSpace(triggerType))
        {
            menu.Items.Add(new MenuItem { Header = "先選觸發器", IsEnabled = false });
        }
        else if (outputs.Count == 0)
        {
            menu.Items.Add(new MenuItem { Header = "這個觸發器沒有輸出", IsEnabled = false });
        }
        else
        {
            string prefix = TriggerOutputCatalog.PrefixFor(triggerType);
            foreach (TriggerOutputDescriptor descriptor in outputs)
            {
                string reference = $"{prefix}.{descriptor.Name}";
                AddValueMenuItem(menu, $"{descriptor.Label}（{TypeName(descriptor.Kind)}）· {reference}",
                    new JsonObject { ["trigger"] = reference }, set, changed, rebuild);
            }
        }
        menu.PlacementTarget = source;
        menu.IsOpen = true;
    }

    private static void AddValueMenuItem(ContextMenu menu, string header, JsonObject expression,
        Action<JsonNode?> set, Action changed, Action rebuild)
    {
        MenuItem item = new() { Header = header };
        item.Click += (_, _) =>
        {
            set(expression);
            changed();
            rebuild();
        };
        menu.Items.Add(item);
    }

    private IReadOnlyList<string> CollectVariableNames()
    {
        List<string> names = [];
        foreach (StepDefinition candidate in BlockEditorModel.Flatten(_model.Rule.Blocks))
        {
            if (candidate.Type != RuleTypes.SetVar)
            {
                continue;
            }
            JsonNode? nameNode = candidate.Params["name"];
            if (nameNode is null || ValueExpression.IsExpression(nameNode))
            {
                continue;
            }
            string name = nameNode.ToString();
            if (VariableStore.IsValidName(name) && !names.Contains(name))
            {
                names.Add(name);
            }
        }
        return names;
    }

    private void BuildTextParts(StackPanel panel, StepDefinition block, Action changed)
    {
        JsonArray parts = block.Params["parts"] as JsonArray ?? new JsonArray();
        block.Params["parts"] = parts;
        if (parts.Count == 0)
        {
            parts.Add(new JsonObject { ["literal"] = "" });
        }
        for (int index = 0; index < parts.Count; index++)
        {
            int slot = index;
            panel.Children.Add(ValueEditor(
                () => parts[slot],
                value => parts[slot] = value,
                parts.Count == 1 ? "文字" : $"文字片段 {slot + 1}",
                changed,
                () =>
                {
                    _model.Select(block.Id);
                    RebuildCanvas();
                },
                460,
                multiline: true,
                remove: parts.Count > 1
                    ? () =>
                    {
                        parts.RemoveAt(slot);
                        _model.Select(block.Id);
                        RebuildCanvas();
                    }
                    : null));
        }
        Button add = new()
        {
            Content = "＋ 文字片段（接在同一個文字值裡）",
            HorizontalAlignment = HorizontalAlignment.Left
        };
        add.Click += (_, _) =>
        {
            parts.Add(new JsonObject { ["literal"] = "" });
            _model.Select(block.Id);
            RebuildCanvas();
        };
        panel.Children.Add(add);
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
            FreezeDragRowHeights();
            ShowDragGhost(_dragBlockId);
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
        DragGhost.Margin = new Thickness(windowPoint.X + 12, windowPoint.Y + 12, 0, 0);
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
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(FocusSelected));
    }

    private void FreezeDragRowHeights()
    {
        if (TriggerRow.ActualHeight > 0)
        {
            TriggerRow.Height = TriggerRow.ActualHeight;
        }
        foreach (ScrollableCard card in _blockCards.Values)
        {
            if (card.ActualHeight > 0)
            {
                card.Height = card.ActualHeight;
            }
        }
    }

    private void ResetDragState()
    {
        _dragCandidate = false;
        _dragActive = false;
        _dragBlockId = null;
        _dragHandle = null;
        if (_dragSourceCard is not null)
        {
            _dragSourceCard.Opacity = 1;
            _dragSourceCard = null;
        }
        _dragTarget = null;
        _lastTraceTarget = null;
        _lastTraceDetail = null;
        _dragCommitted = false;
        DragOverlay.Visibility = Visibility.Collapsed;
        DragGhost.Visibility = Visibility.Collapsed;
        SetInvalidDragCursor(false);
    }

    private void ShowDragGhost(string blockId)
    {
        StepDefinition? block = BlockEditorModel.FindBlock(_model.Rule.Blocks, blockId);
        if (block is null || !_blockCards.TryGetValue(blockId, out ScrollableCard? source))
        {
            return;
        }
        _dragSourceCard = source;
        source.Opacity = 0.4;
        string name = BlockCatalog.Find(block.Type)?.Name ?? block.Type;
        DragGhost.Width = Math.Min(480, Math.Max(240, source.ActualWidth));
        DragGhost.Height = Math.Min(M15DesignSystem.BlockRowMaxHeight,
            Math.Max(M15DesignSystem.BlockRowHeight, source.ActualHeight));
        DragGhostText.Text = $"{name} · {BuildSummary(block)}";
        DragGhost.Visibility = Visibility.Visible;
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

        List<DropTargetMarkerHit> markerHits = [];
        foreach (MarkerInfo info in _markers)
        {
            if (!info.Marker.IsVisible || info.Marker.ActualHeight <= 0)
            {
                continue;
            }
            Rect bounds = info.Marker.TransformToAncestor(this)
                .TransformBounds(new Rect(info.Marker.RenderSize));
            markerHits.Add(new DropTargetMarkerHit(info.Target, bounds));
        }
        BlockDropTarget? markerTarget = ResolveMarkerDropTarget(windowPoint, markerHits);
        if (markerTarget is not null)
        {
            return markerTarget;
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

    internal static BlockDropTarget? ResolveMarkerDropTarget(
        Point point, IEnumerable<DropTargetMarkerHit> markers, double tolerance = 3)
    {
        DropTargetMarkerHit? nearest = null;
        double nearestDistance = double.PositiveInfinity;
        foreach (DropTargetMarkerHit marker in markers)
        {
            Rect hitBounds = marker.Bounds;
            hitBounds.Inflate(0, tolerance);
            if (!hitBounds.Contains(point))
            {
                continue;
            }
            Point center = new(hitBounds.Left + (hitBounds.Width / 2),
                hitBounds.Top + (hitBounds.Height / 2));
            double dx = point.X - center.X;
            double dy = point.Y - center.Y;
            double distance = (dx * dx) + (dy * dy);
            if (distance < nearestDistance)
            {
                nearest = marker;
                nearestDistance = distance;
            }
        }
        return nearest?.Target;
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
            marker.Line.Visibility =
                InsertionMarkerVisibility(_dragActive, target, marker.Target);
        }
        foreach ((string id, ScrollableCard card) in _blockCards)
        {
            SetCardOutline(id, target?.Address.ParentBlockId == id
                ? (Brush)FindResource("AccentBrush")
                : card.Tag is BlockVisualTag tag && tag.Block.Id == _model.SelectedBlockId
                    ? (Brush)FindResource("AccentBrush")
                    : (Brush)FindResource("LineBrush"), 1);
        }
        foreach ((string id, WpfRectangle outline) in _containerOutlines)
        {
            outline.Visibility = target?.Address.ParentBlockId == id
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
        DragOverlay.Visibility = invalidReason is null ? Visibility.Collapsed : Visibility.Visible;
        if (invalidReason is not null)
        {
            DragOverlayText.Text = invalidReason;
        }
    }

    internal static Visibility InsertionMarkerVisibility(
        bool dragActive,
        BlockDropTarget? dragTarget,
        BlockDropTarget markerTarget) =>
        dragActive && dragTarget == markerTarget
            ? Visibility.Visible
            : Visibility.Collapsed;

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
        Key key = args.Key == Key.System ? args.SystemKey : args.Key;
        bool control = args.KeyboardDevice.Modifiers.HasFlag(ModifierKeys.Control);
        bool alt = args.KeyboardDevice.Modifiers.HasFlag(ModifierKeys.Alt);
        if (ModalLayer.Visibility == Visibility.Visible)
        {
            if (key == Key.Escape)
            {
                ClosePlusPanel();
                args.Handled = true;
            }
            else if (key == Key.F && control)
            {
                PanelSearchTextBox.Focus();
                PanelSearchTextBox.SelectAll();
                args.Handled = true;
            }
            else if (key is Key.Down or Key.Up)
            {
                MovePanelSelection(key == Key.Down ? 1 : -1);
                args.Handled = true;
            }
            else if (key == Key.Enter)
            {
                ActivatePanelSelection();
                args.Handled = true;
            }
            return;
        }
        if (_recordingHotkey)
        {
            RecordHotkey(args);
            return;
        }
        if (key == Key.F6)
        {
            ShiftFocus(args.KeyboardDevice.Modifiers.HasFlag(ModifierKeys.Shift));
            args.Handled = true;
            return;
        }
        if (key == Key.F && control)
        {
            BlockDropTarget target = _model.SelectedBlock is StepDefinition selected
                ? InsertionDescription.After(_model.Rule, selected)
                : BlockDropTarget.EndOfRoot(_model.Rule.Blocks.Count);
            FrameworkElement source = _model.SelectedBlockId is not null &&
                                      _blockCards.TryGetValue(_model.SelectedBlockId,
                                          out ScrollableCard? card)
                ? card
                : TriggerRow;
            OpenPlusPanel(PlusPanelTab.Blocks, target, source, panelOpenedByControlF: true);
            args.Handled = true;
            return;
        }
        if (key == Key.Escape)
        {
            if (_dragCandidate || _dragActive)
            {
                CancelPointerDrag();
                args.Handled = true;
                return;
            }
            if (_showTriggerParameters && TriggerParamsPanel.IsKeyboardFocusWithin)
            {
                SetTriggerParametersVisible(false, _activeTriggerChipIndex);
                args.Handled = true;
                return;
            }
            if (Keyboard.FocusedElement is TextBox)
            {
                Keyboard.ClearFocus();
                FocusSelected();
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
        if (IsKeyboardMoveOwnedByFieldOrControl(Keyboard.FocusedElement as DependencyObject))
        {
            return;
        }
        KeyboardMoveDirection? direction = ResolveKeyboardMoveDirection(
            args.Key, args.SystemKey, args.KeyboardDevice.Modifiers);
        if (direction is KeyboardMoveDirection moveDirection)
        {
            ExecuteSelectedKeyboardMove(moveDirection);
            args.Handled = true;
            return;
        }
        if (!_model.IsExpanded(_model.SelectedBlockId ?? "") &&
            key == Key.Enter)
        {
            _model.ToggleExpanded(_model.SelectedBlockId ?? "");
            args.Handled = true;
            return;
        }
        bool handled = key switch
        {
            Key.Up => SelectDocumentBlock(-1),
            Key.Down => SelectDocumentBlock(1),
            Key.Home => SelectDocumentBlockToBoundary(first: true),
            Key.End => SelectDocumentBlockToBoundary(first: false),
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

    internal static KeyboardMoveDirection? ResolveKeyboardMoveDirection(
        Key key, Key systemKey, ModifierKeys modifiers)
    {
        Key effectiveKey = key == Key.System ? systemKey : key;
        bool control = modifiers.HasFlag(ModifierKeys.Control);
        bool alt = modifiers.HasFlag(ModifierKeys.Alt);
        if (control == alt)
        {
            return null;
        }
        return (effectiveKey, control, alt) switch
        {
            (Key.Up, false, true) => KeyboardMoveDirection.SiblingUp,
            (Key.Down, false, true) => KeyboardMoveDirection.SiblingDown,
            (Key.Down, true, false) => KeyboardMoveDirection.IntoFollowingContainer,
            (Key.Up, true, false) => KeyboardMoveDirection.OutOfContainer,
            _ => null
        };
    }

    internal static bool IsKeyboardMoveOwnedByFieldOrControl(DependencyObject? focused) =>
        focused is TextBox or ComboBox or Button;

    private static bool InteractiveBlockDescendant(
        DependencyObject? source, DependencyObject card)
    {
        for (DependencyObject? current = source;
             current is not null && !ReferenceEquals(current, card);
             current = VisualTreeHelper.GetParent(current))
        {
            if (current is TextBox or ComboBox or Button ||
                current is FrameworkElement { Tag: "BlockParameterChip" })
            {
                return true;
            }
        }
        return false;
    }

    internal KeyboardMoveResult ExecuteSelectedKeyboardMove(KeyboardMoveDirection direction)
    {
        SynchronizeSelectionToFocusedBlock();
        KeyboardMoveResult result = _model.MoveSelectedByKeyboard(direction);
        PresentKeyboardMove(result);
        return result;
    }

    private void SynchronizeSelectionToFocusedBlock()
    {
        string? focusedBlockId = _blockCards
            .Where(pair => pair.Value.IsKeyboardFocusWithin)
            .Select(pair => pair.Key)
            .FirstOrDefault();
        if (focusedBlockId is not null &&
            !string.Equals(focusedBlockId, _model.SelectedBlockId,
                StringComparison.OrdinalIgnoreCase))
        {
            _model.Select(focusedBlockId);
        }
    }

    private void PresentKeyboardMove(KeyboardMoveResult result)
    {
        ShowToast(result.Message);
        ShowValidationMessage(result.Message, isError: result.IsRejection);
        if (!result.Changed)
        {
            AnnounceAutomation(result.Message);
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            FocusSelected();
            AnnounceAutomation(result.Message);
        }));
    }

    private void AnnounceAutomation(string message)
    {
        if (_model.SelectedBlockId is null ||
            !_blockCards.TryGetValue(_model.SelectedBlockId, out ScrollableCard? card))
        {
            return;
        }
        AutomationPeer? peer = UIElementAutomationPeer.FromElement(card) ??
                               UIElementAutomationPeer.CreatePeerForElement(card);
        peer?.RaiseNotificationEvent(
            AutomationNotificationKind.ActionCompleted,
            AutomationNotificationProcessing.ImportantMostRecent,
            message,
            "BlockMove");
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

    private bool SelectDocumentBlock(int direction)
    {
        IReadOnlyList<StepDefinition> flat = BlockEditorModel.Flatten(_model.Rule.Blocks);
        int current = _model.SelectedBlockId is null
            ? -1
            : flat.ToList().FindIndex(block => block.Id == _model.SelectedBlockId);
        for (int index = current + direction;
             index >= 0 && index < flat.Count;
             index += direction)
        {
            if (!_blockCards.ContainsKey(flat[index].Id))
            {
                continue;
            }
            _model.Select(flat[index].Id);
            FocusSelected();
            return true;
        }
        return false;
    }

    private bool SelectDocumentBlockToBoundary(bool first)
    {
        IReadOnlyList<StepDefinition> flat = BlockEditorModel.Flatten(_model.Rule.Blocks);
        IEnumerable<StepDefinition> candidates = first ? flat : flat.Reverse();
        StepDefinition? target = candidates.FirstOrDefault(block =>
            _blockCards.ContainsKey(block.Id));
        if (target is null)
        {
            return false;
        }
        _model.Select(target.Id);
        FocusSelected();
        return true;
    }

    private void ShiftFocus(bool backward)
    {
        List<IInputElement> zones = [BackButton, CanvasScroller, WorkStatusBar, SaveButton];
        int current = zones.FindIndex(zone => zone.IsKeyboardFocusWithin);
        int next = current < 0 ? 0 : (current + (backward ? -1 : 1) + zones.Count) % zones.Count;
        zones[next].Focus();
        if (zones[next] == CanvasScroller)
        {
            FocusSelected();
        }
    }

    internal bool RevealAndFocusBlock(string blockId)
    {
        if (BlockEditorModel.FindBlock(_model.Rule.Blocks, blockId) is null)
        {
            return false;
        }
        _model.Select(blockId);
        FocusSelected();
        return _blockCards.TryGetValue(blockId, out ScrollableCard? card) &&
               card.IsKeyboardFocusWithin;
    }

    private void FocusSelected()
    {
        if (_model.SelectedBlockId is null)
        {
            return;
        }

        List<string> ancestorIds = [];
        string currentId = _model.SelectedBlockId;
        while (BlockEditorModel.LocateBlock(_model.Rule.Blocks, currentId) is
               { Address.ParentBlockId: string parentId })
        {
            ancestorIds.Insert(0, parentId);
            currentId = parentId;
        }
        foreach (string ancestorId in ancestorIds)
        {
            _model.SetExpanded(ancestorId, true);
        }

        if (_blockCards.TryGetValue(_model.SelectedBlockId, out ScrollableCard? card))
        {
            card.Focus();
            card.BringIntoView();
        }
    }

    private void SetTriggerParametersVisible(bool visible, int chipIndex)
    {
        if (_closingTriggerParameters)
        {
            return;
        }
        _activeTriggerChipIndex = chipIndex;
        if (visible)
        {
            _showTriggerParameters = true;
            RebuildCanvas();
            MotionTimings timings = MotionPreferences.Timings;
            TriggerParamsPanel.Opacity = 0;
            TriggerParamsScale.ScaleY = 0.96;
            MotionPreferences.AnimateOpacity(TriggerParamsPanel, 0, 1, timings.ChipOpen);
            MotionPreferences.AnimateDouble(TriggerParamsScale, ScaleTransform.ScaleYProperty,
                0.96, 1, timings.ChipOpen);
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                FindVisualChild<TextBox>(TriggerParamsContentPanel)?.Focus()));
            return;
        }

        void CompleteClose()
        {
            _showTriggerParameters = false;
            _closingTriggerParameters = false;
            RebuildCanvas();
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                FocusTriggerChip(chipIndex)));
        }
        MotionTimings closeTimings = MotionPreferences.Timings;
        if (closeTimings.ChipClose <= TimeSpan.Zero)
        {
            CompleteClose();
            return;
        }
        _closingTriggerParameters = true;
        MotionPreferences.AnimateOpacity(TriggerParamsPanel, TriggerParamsPanel.Opacity, 0,
            closeTimings.ChipClose);
        MotionPreferences.AnimateDouble(TriggerParamsScale, ScaleTransform.ScaleYProperty,
            TriggerParamsScale.ScaleY, 0.96, closeTimings.ChipClose);
        DispatcherTimer timer = new() { Interval = closeTimings.ChipClose };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            CompleteClose();
        };
        timer.Start();
    }

    private void FocusTriggerChip(int index)
    {
        if (_triggerChipButtons.Count == 0)
        {
            TriggerRow.Focus();
            return;
        }
        _triggerChipButtons[Math.Clamp(index, 0, _triggerChipButtons.Count - 1)].Focus();
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, index);
            if (child is T found)
            {
                return found;
            }
            T? nested = FindVisualChild<T>(child);
            if (nested is not null)
            {
                return nested;
            }
        }
        return null;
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
            combination => _controller.CanUseHotkey(combination, _model.Rule.Id), checkFileSystem,
            _controller.Rules, allowScripts: _controller.Settings.AllowScripts);
        _lastValidation = result;
        ShowValidation(result);
        return result;
    }

    private void ShowValidation(ValidationResult result)
    {
        ValidationSummaryBorder.Visibility = Visibility.Visible;
        ValidationIssueButtonsPanel.Children.Clear();
        List<ValidationIssue> issues = result.Issues;
        if (issues.Count == 0)
        {
            ValidationSummaryText.Text = "檢查通過：結構、參數與位置均有效。";
            ValidationSummaryText.Foreground = new SolidColorBrush(MediaColor.FromRgb(28, 135, 76));
        }
        else
        {
            ValidationSummaryText.Text = $"發現 {issues.Count} 個錯誤；按下方錯誤可跳轉至積木。";
            ValidationSummaryText.Foreground = Brushes.DarkRed;
            foreach (ValidationIssue issue in issues.Take(6))
            {
                Button jump = new()
                {
                    Content = issue.Message,
                    Style = (Style)FindResource("TextLinkButton"),
                    Height = 28,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Tag = issue.BlockId
                };
                jump.Click += (_, _) =>
                {
                    if (issue.BlockId is not null)
                    {
                        _model.Select(issue.BlockId);
                        _model.SetExpanded(issue.BlockId, true);
                        Dispatcher.BeginInvoke(DispatcherPriority.Input,
                            new Action(FocusSelected));
                    }
                };
                ValidationIssueButtonsPanel.Children.Add(jump);
            }
        }
        MoveToLastButton.Visibility = result.Issues.Any(issue =>
            issue.Message.Contains("只能在外層最後", StringComparison.Ordinal))
            ? Visibility.Visible
            : Visibility.Collapsed;
        foreach ((string id, ScrollableCard card) in _blockCards)
        {
            bool hasError = issues.Any(issue => issue.BlockId == id);
            card.BorderThickness = new Thickness(0);
            SetCardOutline(id, hasError ? Brushes.Red :
                id == _model.SelectedBlockId ? (Brush)FindResource("AccentBrush") :
                (Brush)FindResource("LineBrush"), hasError ? 2 : 1);
        }
    }

    private void ShowValidationMessage(string message, bool isError)
    {
        ValidationSummaryBorder.Visibility = Visibility.Visible;
        ValidationIssueButtonsPanel.Children.Clear();
        ValidationSummaryText.Text = message;
        ValidationSummaryText.Foreground = isError ? Brushes.DarkRed : (Brush)FindResource("MutedBrush");
    }

    private void ClearValidationVisuals()
    {
        ValidationIssueButtonsPanel.Children.Clear();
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
            RuleTypes.SetVar => $"設定變數：{Get(p, "name")}",
            RuleTypes.Text => $"文字：{Truncate(GetTextParts(p), 30)}",
            RuleTypes.Number => $"數字：{Get(p, "value")}",
            RuleTypes.List => "清單",
            RuleTypes.Dictionary => "字典",
            RuleTypes.GetItem => $"取得清單第 {Get(p, "index")} 項",
            RuleTypes.Count => "清單項目數",
            RuleTypes.GetKey => $"取得字典值：{Truncate(Get(p, "key"), 20)}",
            RuleTypes.ParseJson => "JSON 解析",
            RuleTypes.RegexBlock => $"正規表達式：{Truncate(Get(p, "pattern"), 24)}",
            RuleTypes.Script => $"腳本：{Get(p, "language")}",
            RuleTypes.StringOp => Get(p, "mode") switch
            {
                "join" => "字串：合併",
                "split" => "字串：分割",
                "replace" => "字串：取代",
                "case" => "字串：大小寫",
                "length" => "字串：長度",
                "substring" => "字串：子字串",
                _ => "字串：修剪"
            },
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

    private IReadOnlyList<string> TriggerChips()
    {
        JsonObject parameters = _model.Rule.Trigger.Params;
        string[] values = _model.Rule.Trigger.Type switch
        {
            RuleTypes.Usb =>
            [
                PrivacyMasker.GetString(parameters, "volumeLabel"),
                PrivacyMasker.GetString(parameters, "driveLetter")
            ],
            RuleTypes.Wifi => [PrivacyMasker.GetString(parameters, "ssids")],
            RuleTypes.App => [PrivacyMasker.GetString(parameters, "exeName")],
            RuleTypes.Hotkey => [PrivacyMasker.GetString(parameters, "combination")],
            RuleTypes.ProcessStart or RuleTypes.ProcessStop =>
                [$"程式：{PrivacyMasker.GetString(parameters, "processName")}"],
            RuleTypes.Boot =>
                [$"延遲：{PrivacyMasker.GetInt(parameters, "delaySeconds", 30)} 秒"],
            RuleTypes.Idle when PrivacyMasker.GetString(parameters, "mode") == "end" =>
                ["模式：結束閒置"],
            RuleTypes.Idle =>
            [
                "模式：開始閒置",
                $"門檻：{PrivacyMasker.GetInt(parameters, "thresholdMinutes", 10)} 分鐘"
            ],
            RuleTypes.SessionLock =>
                [PrivacyMasker.GetString(parameters, "mode") == "unlock" ? "模式：解鎖" : "模式：鎖定"],
            RuleTypes.AudioDevice =>
                [PrivacyMasker.GetString(parameters, "mode") == "disconnect" ? "模式：移除" : "模式：連接"],
            RuleTypes.PowerSource =>
                [PrivacyMasker.GetString(parameters, "mode") == "battery" ? "模式：改用電池" : "模式：接上 AC"],
            RuleTypes.FolderChange => FolderChips(parameters),
            RuleTypes.Time =>
            [
                PrivacyMasker.GetString(parameters, "mode") switch
                {
                    "once" => "模式：一次",
                    "weekly" => "模式：每週",
                    _ => "模式：每天"
                },
                $"時間：{PrivacyMasker.GetString(parameters, "time")}",
                PrivacyMasker.GetString(parameters, "mode") == "once"
                    ? $"日期：{PrivacyMasker.GetString(parameters, "date")}"
                    : $"星期：{WeekdayLabels(parameters)}"
            ],
            _ => []
        };
        List<string> chips = values.Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value.Replace("\r", "", StringComparison.Ordinal)
                .Replace("\n", "、", StringComparison.Ordinal))
            .ToList();
        if (chips.Count == 0)
        {
            chips.Add(_model.Rule.Trigger.Type switch
            {
                RuleTypes.Usb => "任何磁碟",
                RuleTypes.Wifi => "指定 Wi-Fi",
                RuleTypes.Time => "指定時間",
                RuleTypes.App => "指定程式",
                RuleTypes.Hotkey => "指定快捷鍵",
                RuleTypes.ProcessStart or RuleTypes.ProcessStop => "指定程式",
                RuleTypes.Boot => "Windows 開機後",
                RuleTypes.Idle => "閒置狀態",
                RuleTypes.SessionLock => "鎖定或解鎖",
                RuleTypes.AudioDevice => "預設音訊裝置",
                RuleTypes.PowerSource => "電源來源",
                RuleTypes.FolderChange => "資料夾",
                _ => "參數"
            });
        }
        return chips;
    }

    private static string TriggerPanelDescription(string type) => type switch
    {
        RuleTypes.Usb => "可掛載磁碟插入時觸發",
        RuleTypes.Wifi => "連上指定 Wi-Fi 時觸發",
        RuleTypes.Time => "到指定時間與星期時觸發",
        RuleTypes.App => "程式進入前景或出現視窗時觸發",
        RuleTypes.Hotkey => "按下全域快捷鍵時觸發",
        RuleTypes.ProcessStart => "程式開始執行時觸發",
        RuleTypes.ProcessStop => "程式結束時觸發",
        RuleTypes.Boot => "Windows 開機後延遲觸發",
        RuleTypes.Idle => "進入或結束閒置時觸發",
        RuleTypes.SessionLock => "工作階段鎖定或解鎖時觸發",
        RuleTypes.AudioDevice => "預設播放裝置連接或移除時觸發",
        RuleTypes.PowerSource => "接上電源或改用電池時觸發",
        RuleTypes.FolderChange => "資料夾內容變動時觸發",
        _ => "選擇觸發器"
    };

    private static IReadOnlyList<string> ParameterChips(StepDefinition block)
    {
        JsonObject p = block.Params;
        string[] chips = block.Type switch
        {
            RuleTypes.OpenFolder or RuleTypes.OpenFile =>
                [PrivacyMasker.MaskPath(Get(p, "path"))],
            RuleTypes.RunProgram =>
            [
                PrivacyMasker.MaskPath(Get(p, "path")),
                Truncate(Get(p, "args"), 80),
                PrivacyMasker.MaskPath(Get(p, "workingDir"))
            ],
            RuleTypes.Notify =>
            [
                Truncate(Get(p, "title"), 120),
                Truncate(Get(p, "body"), 200),
                $"聲音：{SoundLabel(Get(p, "sound"))}"
            ],
            RuleTypes.Mute => new[] { Get(p, "mode") switch
            {
                "unmute" => "取消靜音",
                "untilManual" => "直到手動取消",
                _ => $"{Get(p, "muteFor")} 分鐘"
            }},
            RuleTypes.Power => [$"{Get(p, "mode")} · {Get(p, "delaySeconds")} 秒"],
            RuleTypes.FileOp =>
            [
                Get(p, "mode"),
                PrivacyMasker.MaskPath(Get(p, "source")),
                PrivacyMasker.MaskPath(Get(p, "destination"))
            ],
            RuleTypes.WriteFile =>
            [
                Get(p, "mode"),
                PrivacyMasker.MaskPath(Get(p, "path")),
                Truncate(Get(p, "content"), 200)
            ],
            RuleTypes.Clipboard => [Get(p, "mode") == "read" ? "讀取" : "寫入"],
            RuleTypes.PlaySound => [Get(p, "sound"), PrivacyMasker.MaskPath(Get(p, "path"))],
            RuleTypes.Dialog =>
            [
                Truncate(Get(p, "title"), 120),
                Truncate(Get(p, "body"), 200)
            ],
            RuleTypes.Wait => [$"{Get(p, "seconds")} 秒"],
            RuleTypes.Repeat => [$"{Get(p, "count")} 次"],
            RuleTypes.ForEach => ["逐項執行"],
            RuleTypes.If => [Get(p, "match") == "any" ? "任一條件" : "全部條件"],
            RuleTypes.Menu => [$"{GetStringArray(p["options"]).Length} 個選項"],
            RuleTypes.Stop => ["停止整條捷徑"],
            RuleTypes.SetVar => [$"變數：{Get(p, "name")}", Truncate(Get(p, "value"), 80)],
            RuleTypes.Text => [Truncate(GetTextParts(p), 200)],
            RuleTypes.Number => [Get(p, "value")],
            RuleTypes.List => [Truncate(Get(p, "items"), 120)],
            RuleTypes.Dictionary => ["JSON 物件"],
            RuleTypes.GetItem => [$"索引：{Get(p, "index")}"],
            RuleTypes.Count => ["清單長度"],
            RuleTypes.GetKey => [$"鍵：{Truncate(Get(p, "key"), 40)}"],
            RuleTypes.ParseJson => ["文字轉資料"],
            RuleTypes.RegexBlock => [Truncate(Get(p, "pattern"), 60), Get(p, "mode")],
            RuleTypes.StringOp => [Get(p, "mode")],
            RuleTypes.Script => [Get(p, "language"), "腳本"],
            RuleTypes.Skip => ["略過本輪剩餘"],
            _ => []
        };
        return chips.Where(chip => !string.IsNullOrWhiteSpace(chip)).ToList();
    }

    internal static string DropTargetAutomationId(BlockDropTarget target) =>
        $"{SequenceAutomationId(target.Address)}.{target.Index}";

    internal static string SequenceAutomationId(BlockSequenceAddress address)
    {
        if (address.ParentBlockId is null)
        {
            return "Editor.Sequence.Root";
        }
        string kind = address.Kind switch
        {
            BlockSequenceKind.ElseIfBody => $"ElseIf.{address.BranchIndex}",
            BlockSequenceKind.MenuBranch => $"MenuBranch.{address.BranchIndex}",
            _ => address.Kind.ToString()
        };
        return $"Editor.Sequence.Block.{address.ParentBlockId}.{kind}";
    }

    private static Brush CategoryBrush(string type) => new SolidColorBrush(type switch
    {
        _ when type == BlockCatalog.ControlCategory ||
               RuleTypes.ControlFlowTypes.Contains(type) => MediaColor.FromRgb(109, 74, 216),
        _ when type == BlockCatalog.DataCategory ||
               RuleTypes.DataBlockTypes.Contains(type) => MediaColor.FromRgb(14, 116, 144),
        BlockCatalog.ScriptCategory => MediaColor.FromRgb(180, 35, 24),
        _ => MediaColor.FromRgb(42, 145, 94)
    });

    private static Brush CategoryTintBrush(string type) => new SolidColorBrush(
        type == BlockCatalog.ControlCategory || RuleTypes.ControlFlowTypes.Contains(type)
            ? MediaColor.FromRgb(241, 237, 255)
            : type == BlockCatalog.DataCategory || RuleTypes.DataBlockTypes.Contains(type)
                ? MediaColor.FromRgb(230, 245, 248)
                : MediaColor.FromRgb(232, 246, 239));

    private static string SoundLabel(string value) => value.Trim() switch
    {
        "" => "未設定",
        "default" => "預設",
        "information" => "提示",
        "warning" => "警告",
        "error" => "錯誤",
        "file" => ".wav 檔案",
        string other => other
    };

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
            ["mode"] = "daily",
            ["time"] = DateTime.Now.AddMinutes(2).ToString("HH:mm"),
            ["weekdays"] = new JsonArray(Enumerable.Range(0, 7)
                .Select(day => (JsonNode?)JsonValue.Create(day)).ToArray())
        },
        RuleTypes.App => new JsonObject { ["exeName"] = "notepad.exe" },
        RuleTypes.Hotkey => new JsonObject { ["combination"] = "Ctrl+Alt+T" },
        RuleTypes.ProcessStart or RuleTypes.ProcessStop =>
            new JsonObject { ["processName"] = "notepad.exe" },
        RuleTypes.Boot => new JsonObject { ["delaySeconds"] = 30 },
        RuleTypes.Idle => new JsonObject { ["mode"] = "start", ["thresholdMinutes"] = 10 },
        RuleTypes.SessionLock => new JsonObject { ["mode"] = "lock" },
        RuleTypes.AudioDevice => new JsonObject { ["mode"] = "connect" },
        RuleTypes.PowerSource => new JsonObject { ["mode"] = "ac" },
        RuleTypes.FolderChange => new JsonObject
        {
            ["path"] = "",
            ["filter"] = "*.*",
            ["includeSubdirectories"] = false,
            ["events"] = new JsonArray("created", "changed", "deleted", "renamed")
        },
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

    private static string[] FolderChips(JsonObject parameters)
    {
        string path = PrivacyMasker.GetString(parameters, "path");
        bool include = false;
        try
        {
            include = parameters["includeSubdirectories"]?.GetValue<bool>() == true;
        }
        catch (InvalidOperationException)
        {
        }
        string[] events = parameters["events"] is JsonArray array
            ? array.Select(node => node?.ToString() switch
            {
                "created" => "新增",
                "changed" => "修改",
                "deleted" => "刪除",
                "renamed" => "重新命名",
                _ => ""
            }).Where(value => value.Length > 0).ToArray()
            : ["新增", "修改", "刪除", "重新命名"];
        return new[]
        {
            $"資料夾：{path}",
            $"篩選：{PrivacyMasker.GetString(parameters, "filter")}",
            include ? "含子資料夾" : "不含子資料夾",
            $"事件：{string.Join('／', events)}"
        }.Where(value => !value.EndsWith("：", StringComparison.Ordinal)).ToArray();
    }

    private static string WeekdayLabels(JsonObject parameters)
    {
        string[] names = ["日", "一", "二", "三", "四", "五", "六"];
        if (parameters["weekdays"] is not JsonArray days || days.Count == 0)
        {
            return "每天";
        }
        return string.Join('、', days.Select(node =>
                int.TryParse(node?.ToString(), out int day) && day is >= 0 and <= 6
                    ? names[day]
                    : "")
            .Where(value => value.Length > 0));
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

    private static string GetTextParts(JsonObject parameters)
    {
        if (parameters["parts"] is JsonArray parts)
        {
            return string.Concat(parts.Select(ValueLabel));
        }
        return ValueLabel(parameters["text"]);
    }

    private static string Get(JsonObject parameters, string key) =>
        ValueLabel(parameters[key]);

    internal static string ValueLabel(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            if (obj.ContainsKey("variable"))
            {
                return $"⟨變數：{obj["variable"]}⟩";
            }
            if (obj.ContainsKey("magic"))
            {
                string magic = obj["magic"]?.ToString() ?? "";
                return magic switch
                {
                    "previousOutput" => "⟨上一步輸出⟩",
                    "item" => "⟨目前項目⟩",
                    "index" => "⟨目前索引⟩",
                    "menuChoice" => "⟨選單選項⟩",
                    "now" => obj["format"]?.ToString() == "time"
                        ? "⟨目前時間 HH:mm⟩"
                        : "⟨目前時間⟩",
                    _ => $"⟨{magic}⟩"
                };
            }
            if (obj.ContainsKey("trigger"))
            {
                return $"⟨觸發器輸出：{obj["trigger"]}⟩";
            }
            if (obj.ContainsKey("literal"))
            {
                return obj["literal"]?.ToString() ?? "";
            }
        }
        return node?.ToString() ?? "";
    }

    private static string ShortPath(string path) => PrivacyMasker.MaskPath(path);

    private static string Truncate(string value, int length) =>
        value.Length <= length ? value : value[..length] + "…";

    private sealed record BlockVisualTag(StepDefinition Block, BlockSequenceAddress Address, int Index = 0);
    private sealed record BlockCardContext(
        BlockSequenceAddress Address, int Index, int Depth, StackPanel Body, TextBlock Summary);
    private sealed record MarkerInfo(
        BlockDropTarget Target, DropTargetMarker Marker, Border Line);
}
