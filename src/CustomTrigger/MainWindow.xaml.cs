using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Effects;
using CustomTrigger.Models;
using CustomTrigger.Services;
using CustomTrigger.UI;
using CustomTrigger.Editing;
using MediaColor = System.Windows.Media.Color;
using WpfPath = System.Windows.Shapes.Path;

namespace CustomTrigger;

public partial class MainWindow : Window
{
    private readonly AppController _controller;
    private readonly List<ScrollableCard> _ruleCards = [];
    private int _lastRuleCardNavigationIndex = -1;
    private DateTimeOffset _lastRuleCardFocusAt;
    private bool _allowClose;
    private bool _openingEditor;

    public MainWindow(AppController controller)
    {
        _controller = controller;
        InitializeComponent();
        _controller.RulesChanged += Controller_RulesChanged;
        _controller.PauseChanged += Controller_PauseChanged;
        Closing += MainWindow_Closing;
        PreviewKeyDown += MainWindow_PreviewKeyDown;
        PreviewKeyUp += MainWindow_PreviewKeyUp;
        SizeChanged += (_, _) => UpdateResponsiveGrid();
        ContentHost.SizeChanged += (_, _) => UpdateResponsiveGrid();
        Loaded += (_, _) => UpdateResponsiveGrid();
        Refresh();
    }

    public void AllowClose() => _allowClose = true;

    public bool IsFunctionalEmptyState =>
        _controller.Rules.Count == 0 &&
        EmptyPanel.Visibility == Visibility.Visible &&
        RulesPanel.Visibility == Visibility.Collapsed &&
        EmptyTitleText.Text == "還沒有捷徑" &&
        EmptyExplanationText.Text == "選一個觸發器，再依序加入動作，就能建立第一個捷徑。" &&
        EmptyNewButton.Content?.ToString() == "＋ 新建捷徑";

    public int ExistingTemplateEntryCount => 0;
    public int RuleColumnCount => FindRuleGrid()?.Columns ?? 0;
    public int RenderedRuleCount => _ruleCards.Count;
    internal IReadOnlyList<ScrollableCard> RuleCardsSnapshot => _ruleCards;
    internal int LastRuleCardNavigationIndex => _lastRuleCardNavigationIndex;
    internal AutomationPeer RuleCardsPeer =>
        UIElementAutomationPeer.CreatePeerForElement(RulesItems);
    internal string SearchPlaceholder => RuleSearchTextBox.Tag?.ToString() ?? "";
    internal Func<Rule, PlusPanelTab?, RuleEditorWindow?>? EditorFactory { get; set; }

    public void Refresh()
    {
        RenderRuleCards();

        bool empty = _controller.Rules.Count == 0;
        EmptyPanel.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        RulesPanel.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        PauseBanner.Visibility = _controller.IsPaused ? Visibility.Visible : Visibility.Collapsed;
        StatusText.Text = _controller.StatusMessage;
        UpdateResponsiveGrid();
    }

    private void RenderRuleCards()
    {
        RulesItems.Children.Clear();
        _ruleCards.Clear();
        string query = RuleSearchTextBox?.Text.Trim() ?? "";
        List<Rule> visible = _controller.Rules.Where(rule =>
                query.Length == 0 ||
                rule.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                TriggerSentence(rule).Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();
        foreach (Rule rule in visible)
        {
            ScrollableCard card = CreateRuleCard(rule);
            _ruleCards.Add(card);
            RulesItems.Children.Add(card);
        }
        RuleCountText.Text = query.Length == 0
            ? $"{_controller.Rules.Count} 條捷徑"
            : $"{visible.Count} / {_controller.Rules.Count} 條捷徑";
        UpdateResponsiveGrid();
    }

    private void Controller_RulesChanged(object? sender, EventArgs e) => Dispatcher.InvokeAsync(Refresh);

    private void Controller_PauseChanged(object? sender, EventArgs e) => Dispatcher.InvokeAsync(Refresh);

    private RuleCardGrid? FindRuleGrid()
    {
        return RulesItems;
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

    private void UpdateResponsiveGrid()
    {
        RuleCardGrid? grid = FindRuleGrid();
        if (grid is null)
        {
            return;
        }
        grid.Columns = M15DesignSystem.RuleColumnCount(Math.Max(0, ContentHost.ActualWidth));
    }

    private ScrollableCard CreateRuleCard(Rule rule)
    {
        bool failed = rule.LastResult is RunResults.Failed or RunResults.Partial;
        bool waiting = rule.LastResult is null or RunResults.Missed or RunResults.Skipped;
        bool expired = rule.ExpiredAt is not null;
        bool paused = !rule.Enabled || _controller.IsPaused;
        RuleAccent accent = RuleVisualPalette.For(rule.Id);
        ScrollableCard card = new()
        {
            MinHeight = M15DesignSystem.RuleCardMinHeight,
            Margin = new Thickness(0),
            Padding = new Thickness(18),
            Background = paused
                ? new SolidColorBrush(MediaColor.FromRgb(252, 252, 254))
                : (Brush)FindResource("SurfaceBrush"),
            BorderBrush = (Brush)FindResource("BorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = (CornerRadius)FindResource("RadiusCard"),
            Tag = rule.Id,
            Cursor = System.Windows.Input.Cursors.Hand,
            Effect = new DropShadowEffect
            {
                Color = MediaColor.FromRgb(16, 24, 40),
                BlurRadius = 2,
                ShadowDepth = 1,
                Direction = 270,
                Opacity = 0.04
            }
        };
        card.MouseEnter += (_, _) =>
        {
            card.BorderBrush = (Brush)FindResource("RuleCardHoverBorderBrush");
            card.Effect = new DropShadowEffect
            {
                Color = MediaColor.FromRgb(16, 24, 40),
                BlurRadius = 24,
                ShadowDepth = 4,
                Direction = 270,
                Opacity = 0.08
            };
            MotionBehavior.AnimateCardLift(card, hovered: true);
        };
        card.MouseLeave += (_, _) =>
        {
            card.BorderBrush = (Brush)FindResource("BorderBrush");
            card.Effect = new DropShadowEffect
            {
                Color = MediaColor.FromRgb(16, 24, 40),
                BlurRadius = 2,
                ShadowDepth = 1,
                Direction = 270,
                Opacity = 0.04
            };
            MotionBehavior.AnimateCardLift(card, hovered: false);
        };
        card.PreviewMouseLeftButtonDown += (_, _) =>
        {
            card.RequestFocus();
            MotionPreferences.AnimateTranslate(card, 0, MotionPreferences.Timings.Press);
            card.Effect = new DropShadowEffect
            {
                Color = MediaColor.FromRgb(16, 24, 40),
                BlurRadius = 2,
                ShadowDepth = 1,
                Direction = 270,
                Opacity = 0.04
            };
        };
        card.PreviewMouseLeftButtonUp += (_, args) =>
        {
            MotionPreferences.AnimateTranslate(card, -1, MotionPreferences.Timings.Release);
            args.Handled = TryOpenRuleCardEditor(card);
        };
        Grid grid = new();
        grid.Background = Brushes.Transparent;
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        Grid header = new();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Border iconTile = new()
        {
            Width = 42,
            Height = 42,
            CornerRadius = new CornerRadius(11),
            Background = RuleVisualPalette.Gradient(accent, paused),
            Child = LucideIcons.Create(LucideIcons.TriggerIcon(rule.Trigger.Type), 20,
                paused
                    ? (Brush)FindResource("PausedRuleIconBrush")
                    : new SolidColorBrush(accent.Foreground))
        };
        header.Children.Add(iconTile);

        TextBlock title = new()
        {
            Text = rule.Name,
            Style = (Style)FindResource("TextRuleStyle"),
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = rule.Name,
            Margin = new Thickness(12, 1, 10, 0),
            Foreground = paused
                ? (Brush)FindResource("TextSecondaryBrush")
                : (Brush)FindResource("TextPrimaryBrush")
        };
        Grid.SetColumn(title, 1);
        header.Children.Add(title);
        WpfPath chevron = LucideIcons.Create("chevron-right", 18,
            (Brush)FindResource("TextMutedBrush"));
        chevron.VerticalAlignment = VerticalAlignment.Top;
        chevron.Margin = new Thickness(4, 10, 0, 0);
        Grid.SetColumn(chevron, 2);
        header.Children.Add(chevron);
        grid.Children.Add(header);

        bool hasScript = BlockEditorModel.Flatten(rule.Blocks)
            .Any(block => block.Type == RuleTypes.Script);
        TextBlock subtitle = new()
        {
            Text = (hasScript ? "含腳本 · " : "") +
                   $"{TriggerSentence(rule)} · {BlockEditorModel.CountBlocks(rule.Blocks)} 個動作",
            FontSize = 13,
            Foreground = hasScript
                ? new SolidColorBrush(MediaColor.FromRgb(180, 35, 24))
                : (Brush)FindResource("TextMutedBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(54, 8, 0, 0)
        };
        if (hasScript)
        {
            AutomationProperties.SetName(subtitle, "此捷徑包含腳本");
        }
        Grid.SetRow(subtitle, 1);
        grid.Children.Add(subtitle);

        Grid footer = new() { Margin = new Thickness(54, 14, 0, 0) };
        footer.ColumnDefinitions.Add(new ColumnDefinition());
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetRow(footer, 2);
        TextBlock lastRun = new()
        {
            Text = rule.LastRunAt is null
                ? "尚未執行"
                : $"上次 {rule.LastRunAt.Value.ToLocalTime():HH:mm}",
            ToolTip = rule.LastRunAt is null
                ? "尚未執行"
                : $"上次 {rule.LastRunAt.Value.ToLocalTime():yyyy-MM-dd HH:mm}",
            Style = (Style)FindResource("TextCaptionStyle"),
            Foreground = (Brush)FindResource("TextMutedBrush"),
            Width = M15DesignSystem.TimeColumnWidth,
            TextAlignment = TextAlignment.Right,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center
        };
        footer.Children.Add(lastRun);

        (string statusText, Brush statusBack, Brush statusFore) = expired
            ? ("已過期", (Brush)FindResource("SurfaceSunkenBrush"), (Brush)FindResource("TextSecondaryBrush"))
            : paused
                ? ("已暫停", (Brush)FindResource("SurfaceSunkenBrush"), (Brush)FindResource("TextSecondaryBrush"))
            : failed
                ? ("失敗", (Brush)FindResource("DangerTintBrush"), (Brush)FindResource("DangerBrush"))
                : waiting
                    ? ("等待中", (Brush)FindResource("WarningTintBrush"), (Brush)FindResource("WarningBrush"))
                    : ("成功", (Brush)FindResource("SuccessTintBrush"), (Brush)FindResource("SuccessBrush"));
        string statusIcon = expired
            ? "clock"
            : paused
            ? "power"
            : failed ? "triangle-alert" : waiting ? "timer" : "check";
        StackPanel statusContent = new()
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        WpfPath statusGlyph = LucideIcons.Create(statusIcon, 12, statusFore);
        statusContent.Children.Add(statusGlyph);
        statusContent.Children.Add(new TextBlock
        {
            Text = statusText,
            FontSize = 12,
            FontWeight = FontWeights.Medium,
            Foreground = statusFore,
            Margin = new Thickness(4, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        Border status = new()
        {
            Style = (Style)FindResource("PillBorder"),
            Background = statusBack,
            Child = statusContent
        };
        status.Opacity = 1;
        status.Loaded += (_, _) => MotionPreferences.AnimateOpacity(status, status.Opacity,
            1, MotionPreferences.Timings.StatusChange);
        Grid.SetColumn(status, 1);
        footer.Children.Add(status);
        grid.Children.Add(footer);

        ContextMenu menu = new();
        MenuItem run = new() { Header = "立即執行", Tag = rule.Id };
        run.Click += RunRule_Click;
        MenuItem edit = new() { Header = "編輯", Tag = rule.Id };
        edit.Click += EditRule_Click;
        MenuItem copy = new() { Header = "複製", Tag = rule.Id };
        copy.Click += CopyRule_Click;
        string? activeRunId = _controller.ExecutionService.ActiveRunId(rule.Id);
        if (activeRunId is not null)
        {
            MenuItem cancelRun = new() { Header = "取消本輪", Tag = activeRunId };
            cancelRun.Click += CancelRun_Click;
            menu.Items.Add(cancelRun);
            menu.Opened += (_, _) => _controller.SelectRun(activeRunId);
        }
        MenuItem delete = new() { Header = "刪除", Tag = rule.Id };
        delete.Click += DeleteRule_Click;
        menu.Items.Add(run);
        menu.Items.Add(edit);
        menu.Items.Add(copy);
        menu.Items.Add(delete);
        card.ContextMenu = menu;
        Grid hitRoot = new();
        hitRoot.Children.Add(new System.Windows.Shapes.Rectangle
        {
            Fill = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        });
        hitRoot.Children.Add(grid);
        card.Child = hitRoot;
        card.InvokeRequested += (_, _) => Dispatcher.BeginInvoke(
            new Action(() => OpenEditor(rule.Clone())));
        card.FocusRequested += (_, _) =>
        {
            _lastRuleCardNavigationIndex = _ruleCards.IndexOf(card);
            _lastRuleCardFocusAt = DateTimeOffset.UtcNow;
        };
        card.RequestBringIntoView += (_, args) =>
        {
            EnsureRuleCardVisible(card);
            args.Handled = true;
        };
        card.LostKeyboardFocus += (_, args) =>
            RestoreRuleCardFocusFromWindow(card, args.NewFocus);
        AutomationProperties.SetName(card,
            $"{rule.Name}，{TriggerSentence(rule)}，{statusText}");
        AutomationProperties.SetAutomationId(card, $"RuleCard.{rule.Id}");
        card.KeyDown += (_, args) =>
        {
            int index = _ruleCards.IndexOf(card);
            int columns = Math.Max(1, RuleColumnCount);
            if (args.Key is System.Windows.Input.Key.Enter or System.Windows.Input.Key.Space)
            {
                args.Handled = TryOpenRuleCardFromKeyboard(card, args.Key);
            }
            else if (NavigateRuleCards(index, args.Key))
            {
                args.Handled = true;
            }
        };
        card.Focusable = true;
        return card;
    }

    private void CancelRun_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string runId } && _controller.CancelRun(runId))
        {
            _controller.SetStatus("已取消本輪。");
            Refresh();
        }
    }

    private bool FocusRuleCard(int index)
    {
        if (index < 0 || index >= _ruleCards.Count)
        {
            return false;
        }
        ScrollableCard card = _ruleCards[index];
        _lastRuleCardNavigationIndex = index;
        EnsureRuleCardVisible(card);
        _ = card.RequestFocus();
        return true;
    }

    private static void EnsureRuleCardVisible(ScrollableCard card)
    {
        DependencyObject? ancestor = VisualTreeHelper.GetParent(card);
        while (ancestor is not null and not ScrollViewer)
        {
            ancestor = VisualTreeHelper.GetParent(ancestor);
        }
        if (ancestor is not ScrollViewer scroller || card.ActualHeight <= 0)
        {
            return;
        }

        scroller.UpdateLayout();
        Point origin = card.TranslatePoint(new Point(0, 0), scroller);
        double targetOffset = scroller.VerticalOffset;
        if (origin.Y < 8)
        {
            targetOffset += origin.Y - 8;
        }
        else if (origin.Y + card.ActualHeight > scroller.ViewportHeight - 8)
        {
            targetOffset += origin.Y + card.ActualHeight -
                scroller.ViewportHeight + 8;
        }
        scroller.ScrollToVerticalOffset(Math.Clamp(targetOffset, 0,
            Math.Max(0, scroller.ScrollableHeight)));
        scroller.UpdateLayout();
    }

    private void RestoreRuleCardFocusFromWindow(ScrollableCard card,
        IInputElement? newFocus)
    {
        if (newFocus is not Window ||
            System.Windows.Input.Mouse.LeftButton ==
                System.Windows.Input.MouseButtonState.Pressed ||
            DateTimeOffset.UtcNow - _lastRuleCardFocusAt >
                TimeSpan.FromSeconds(2))
        {
            return;
        }
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,
            new Action(() =>
            {
                if (System.Windows.Input.Keyboard.FocusedElement is Window &&
                    _lastRuleCardNavigationIndex == _ruleCards.IndexOf(card))
                {
                    _ = card.RequestFocus();
                }
            }));
    }

    internal bool NavigateRuleCards(int currentIndex, System.Windows.Input.Key key)
    {
        int destination = GetRuleCardNavigationDestination(currentIndex, key,
            _ruleCards.Count, Math.Max(1, RuleColumnCount));
        return destination != currentIndex && FocusRuleCard(destination);
    }

    internal static int GetRuleCardNavigationDestination(int currentIndex,
        System.Windows.Input.Key key, int count, int columns)
    {
        if (count <= 0)
        {
            return -1;
        }
        columns = Math.Max(1, columns);
        int destination = key switch
        {
            System.Windows.Input.Key.Left => currentIndex - 1,
            System.Windows.Input.Key.Right => currentIndex + 1,
            System.Windows.Input.Key.Up => currentIndex - columns,
            System.Windows.Input.Key.Down => currentIndex + columns,
            System.Windows.Input.Key.Home => 0,
            System.Windows.Input.Key.End => count - 1,
            _ => currentIndex
        };
        return destination >= 0 && destination < count ? destination : currentIndex;
    }

    private void RulesItems_PreviewKeyDown(object sender,
        System.Windows.Input.KeyEventArgs e)
    {
        if (System.Windows.Input.Keyboard.FocusedElement is DependencyObject focused &&
            HandleRuleCardKey(focused, e.Key))
        {
            e.Handled = true;
        }
    }

    private void MainWindow_PreviewKeyDown(object sender,
        System.Windows.Input.KeyEventArgs e)
    {
        if (System.Windows.Input.Keyboard.FocusedElement is DependencyObject focused &&
            HandleRuleCardKey(focused, e.Key))
        {
            e.Handled = true;
        }
    }

    private void MainWindow_PreviewKeyUp(object sender,
        System.Windows.Input.KeyEventArgs e)
    {
        if (System.Windows.Input.Keyboard.FocusedElement is DependencyObject focused &&
            FindRuleCard(focused) is not null && IsRuleCardNavigationKey(e.Key))
        {
            e.Handled = true;
        }
    }

    internal bool HandleRuleCardKey(DependencyObject? focused,
        System.Windows.Input.Key key)
    {
        if (focused is null || FindRuleCard(focused) is not ScrollableCard card)
        {
            return false;
        }
        if (key is System.Windows.Input.Key.Enter or System.Windows.Input.Key.Space)
        {
            return TryOpenRuleCardFromKeyboard(card, key);
        }
        if (!IsRuleCardNavigationKey(key))
        {
            return false;
        }
        _ = NavigateRuleCards(_ruleCards.IndexOf(card), key);
        return true;
    }

    private static bool IsRuleCardNavigationKey(System.Windows.Input.Key key) =>
        key is System.Windows.Input.Key.Left or System.Windows.Input.Key.Right or
        System.Windows.Input.Key.Up or System.Windows.Input.Key.Down or
        System.Windows.Input.Key.Home or System.Windows.Input.Key.End;

    internal bool TryOpenRuleCardFromKeyboard(DependencyObject? focused,
        System.Windows.Input.Key key)
    {
        if (key is not (System.Windows.Input.Key.Enter or System.Windows.Input.Key.Space) ||
            focused is null || FindRuleCard(focused) is not ScrollableCard card)
        {
            return false;
        }
        return TryOpenRuleCardEditor(card);
    }

    internal bool TryOpenRuleCardEditor(ScrollableCard card)
    {
        if (card.Tag is not string id ||
            _controller.FindRule(id) is not Rule rule)
        {
            return false;
        }
        OpenEditor(rule.Clone());
        return true;
    }

    private static ScrollableCard? FindRuleCard(DependencyObject source)
    {
        DependencyObject? current = source;
        while (current is not null)
        {
            if (current is ScrollableCard card)
            {
                return card;
            }
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    private void RuleSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (RuleSearchTextBox is not null && RulesItems is not null)
        {
            RenderRuleCards();
        }
    }

    private void RuleSearch_PreviewKeyDown(object sender,
        System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Down && _ruleCards.Count > 0)
        {
            FocusRuleCard(0);
            e.Handled = true;
        }
        else if (e.Key == System.Windows.Input.Key.Enter && _ruleCards.Count > 0 &&
                 _ruleCards[0].Tag is string id &&
                 _controller.FindRule(id) is Rule rule)
        {
            OpenEditor(rule.Clone());
            e.Handled = true;
        }
    }

    private void NewButton_Click(object sender, RoutedEventArgs e)
    {
        OpenEditor(TemplateFactory.NewBlankRule());
    }

    private void EmptyTemplateButton_Click(object sender, RoutedEventArgs e)
    {
        OpenEditor(TemplateFactory.NewBlankRule(), PlusPanelTab.Templates);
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

    private void OpenEditor(Rule rule, PlusPanelTab? initialTab = null)
    {
        if (_openingEditor)
        {
            return;
        }
        _openingEditor = true;
        try
        {
            if (EditorFactory is not null)
            {
                _ = EditorFactory(rule.Clone(), initialTab);
                return;
            }
            RuleEditorWindow editor = new(_controller, rule, initialTab) { Owner = this };
            editor.ShowDialog();
        }
        finally
        {
            _openingEditor = false;
        }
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
        if (sender is not FrameworkElement element || element.Tag is not string id ||
            _controller.FindRule(id) is not Rule rule)
        {
            return;
        }
        element.IsEnabled = false;
        try
        {
            await _controller.ExecuteManualAsync(rule);
        }
        finally
        {
            element.IsEnabled = true;
        }
    }

    private void ResumeButton_Click(object sender, RoutedEventArgs e) => _controller.SetPaused(false);

    private void HistoryButton_Click(object sender, RoutedEventArgs e)
    {
        HistoryWindow window = new(_controller) { Owner = this };
        window.ShowDialog();
    }

    private void ImportButton_Click(object sender, RoutedEventArgs e)
    {
        Microsoft.Win32.OpenFileDialog dialog = new()
        {
            Title = "匯入捷徑",
            Filter = "CustomTrigger 捷徑 (*.ctrule)|*.ctrule|JSON (*.json)|*.json",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }
        string json;
        try
        {
            json = File.ReadAllText(dialog.FileName, Encoding.UTF8);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "無法讀取檔案：" + exception.Message, "匯入",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        RuleImportResult result = RulePackageService.Import(json);
        if (!result.IsValid)
        {
            MessageBox.Show(this, result.Error ?? "匯入失敗。", "匯入",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        int scripts = result.Rules.Count(rule =>
            rule.Blocks.Any(block => block.Type == RuleTypes.Script) ||
            BlockEditorModel.Flatten(rule.Blocks).Any(block => block.Type == RuleTypes.Script));
        string preview = string.Join(Environment.NewLine,
            result.Rules.Take(8).Select(rule => "・" + rule.Name));
        if (result.Rules.Count > 8)
        {
            preview += Environment.NewLine + $"…另有 {result.Rules.Count - 8} 條";
        }
        string message = $"將匯入 {result.Rules.Count} 條捷徑（全部停用）：" +
                         Environment.NewLine + Environment.NewLine + preview;
        if (scripts > 0)
        {
            message += Environment.NewLine + Environment.NewLine +
                       $"其中 {scripts} 條含腳本；匯入後必須重新勾選同意才能執行。";
        }
        if (result.Warnings.Count > 0)
        {
            message += Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine,
                result.Warnings.Take(5));
        }
        message += Environment.NewLine + Environment.NewLine + "要繼續嗎？";
        if (MessageBox.Show(this, message, "匯入預覽", MessageBoxButton.OKCancel,
                MessageBoxImage.Information) != MessageBoxResult.OK)
        {
            return;
        }
        foreach (Rule rule in result.Rules)
        {
            _controller.AddRule(rule);
        }
        MessageBox.Show(this, $"已匯入 {result.Rules.Count} 條捷徑（停用）。", "匯入",
            MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ExportButton_Click(object sender, RoutedEventArgs e)
    {
        IReadOnlyList<Rule> rules = _controller.Rules;
        if (rules.Count == 0)
        {
            MessageBox.Show(this, "目前沒有可匯出的捷徑。", "匯出",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        Microsoft.Win32.SaveFileDialog dialog = new()
        {
            Title = "匯出捷徑",
            Filter = "CustomTrigger 捷徑 (*.ctrule)|*.ctrule",
            FileName = "CustomTrigger-rules.ctrule",
            AddExtension = true,
            DefaultExt = ".ctrule"
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }
        try
        {
            File.WriteAllText(dialog.FileName, RulePackageService.Export(rules),
                new UTF8Encoding(false));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "無法寫入檔案：" + exception.Message, "匯出",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        MessageBox.Show(this, $"已匯出 {rules.Count} 條捷徑（不含日誌、歷史與設定）。", "匯出",
            MessageBoxButton.OK, MessageBoxImage.Information);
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
            RuleTypes.ProcessStart => $"當 {PrivacyMasker.GetString(parameters, "processName")} 啟動",
            RuleTypes.ProcessStop => $"當 {PrivacyMasker.GetString(parameters, "processName")} 結束",
            RuleTypes.Boot => $"Windows 開機後 {PrivacyMasker.GetInt(parameters, "delaySeconds", 30)} 秒",
            RuleTypes.Idle => PrivacyMasker.GetString(parameters, "mode") == "end"
                ? "當閒置結束"
                : $"當閒置 {PrivacyMasker.GetInt(parameters, "thresholdMinutes", 10)} 分鐘後",
            RuleTypes.SessionLock => PrivacyMasker.GetString(parameters, "mode") == "unlock"
                ? "當工作階段解鎖"
                : "當工作階段鎖定",
            RuleTypes.AudioDevice => PrivacyMasker.GetString(parameters, "mode") == "disconnect"
                ? "當預設音訊裝置移除"
                : "當預設音訊裝置連接",
            RuleTypes.PowerSource => PrivacyMasker.GetString(parameters, "mode") == "battery"
                ? "當改用電池"
                : "當接上 AC",
            RuleTypes.FolderChange =>
                $"當 {PrivacyMasker.GetString(parameters, "path")} 有變動",
            _ => "含新版觸發器"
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
        RuleTypes.SetVar => "設定變數",
        RuleTypes.Text => "文字",
        RuleTypes.Number => "數字",
        RuleTypes.List => "清單",
        RuleTypes.Dictionary => "字典",
        RuleTypes.GetItem => "取清單項目",
        RuleTypes.Count => "清單項目數",
        RuleTypes.GetKey => "取字典值",
        RuleTypes.ParseJson => "JSON 解析",
        RuleTypes.RegexBlock => "正規表達式",
        RuleTypes.StringOp => "字串操作",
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
