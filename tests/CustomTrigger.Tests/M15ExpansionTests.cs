using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using CustomTrigger.Editing;
using CustomTrigger.Models;
using CustomTrigger.UI;
using WpfPoint = System.Windows.Point;
using WpfSize = System.Windows.Size;
using WpfRect = System.Windows.Rect;

namespace CustomTrigger.Tests;

internal static partial class Program
{
    private static Task TestM15A39ToA43Async()
    {
        string root = FindProjectRoot();
        string tokens = File.ReadAllText(Path.Combine(root, "src", "CustomTrigger",
            "Themes", "SemanticTokens.xaml"));
        string main = File.ReadAllText(Path.Combine(root, "src", "CustomTrigger",
            "MainWindow.xaml.cs"));
        string history = File.ReadAllText(Path.Combine(root, "src", "CustomTrigger",
            "HistoryWindow.xaml.cs"));

        const string fontChain = "Segoe UI Variable Text, Segoe UI, Microsoft JhengHei UI, " +
                                 "Microsoft JhengHei, Microsoft YaHei UI, Microsoft YaHei";
        True(tokens.Contains(fontChain, StringComparison.Ordinal),
            "The six-family system-font fallback chain is missing.");
        True(tokens.Contains("#FF68707E", StringComparison.Ordinal) &&
             tokens.Contains("#FF0F7A52", StringComparison.Ordinal),
            "TextMuted and Success must use the v1.5 AA values.");

        string[] typographyStyles =
        [
            "TextDisplayStyle", "TextHeadingStyle", "TextWindowStyle", "TextRuleStyle",
            "TextBodyStrongStyle", "TextBodyStyle", "TextSecondaryStyle", "TextCaptionStyle",
            "TextPillStyle", "TextChipStyle", "TextLabelStyle", "TextMonoStyle"
        ];
        foreach (string style in typographyStyles)
        {
            True(tokens.Contains($"x:Key=\"{style}\"", StringComparison.Ordinal),
                $"Missing semantic typography style {style}.");
        }

        Equal(64d, M15DesignSystem.TimeColumnWidth);
        Equal(56d, M15DesignSystem.DurationColumnWidth);
        True(main.Contains("ToolTip = rule.Name", StringComparison.Ordinal) &&
             main.Contains("TextWrapping = TextWrapping.NoWrap", StringComparison.Ordinal) &&
             !main.Contains("MaxHeight = 44", StringComparison.Ordinal),
            "Main-card rule names must be single-line, ellipsized, and expose the full tooltip.");
        True(history.Contains("M15DesignSystem.DurationColumnWidth", StringComparison.Ordinal) &&
             history.Contains("M15DesignSystem.TimeColumnWidth", StringComparison.Ordinal) &&
             history.Contains("ToolTip = record.RuleName", StringComparison.Ordinal) &&
             history.Contains("TextWrapping = TextWrapping.NoWrap", StringComparison.Ordinal),
            "History timing columns and single-line rule-name tooltip contract are incomplete.");

        string[] fontExtensions = [".ttf", ".otf", ".ttc", ".woff", ".woff2"];
        string[] packagedFonts = Directory.EnumerateFiles(
                Path.Combine(root, "src"), "*", SearchOption.AllDirectories)
            .Where(path => fontExtensions.Contains(Path.GetExtension(path),
                StringComparer.OrdinalIgnoreCase))
            .ToArray();
        Equal(0, packagedFonts.Length);
        return Task.CompletedTask;
    }

    private static Task TestM15A32ToA38Async()
    {
        Equal(40d, M15DesignSystem.BlockRowHeight);
        Equal(64d, M15DesignSystem.BlockRowMaxHeight);
        Equal(48d, M15DesignSystem.BlockTwoLineIndent);
        Equal(48d, M15DesignSystem.BlockActionReserve);
        Equal(32d, M15DesignSystem.FieldHeight);
        Equal(96d, M15DesignSystem.FieldMaxHeight);
        Equal(360d, M15DesignSystem.ParamsMaxHeight);
        Equal(424d, M15DesignSystem.BlockMaxHeight);
        Equal(40d, M15DesignSystem.CollapsedRowHeight(false));
        Equal(64d, M15DesignSystem.CollapsedRowHeight(true));

        RunOnSta(() =>
        {
            AdaptiveChipPanel panel = new() { Width = 120 };
            TextBlock title = new() { Text = "通知" };
            Border first = new() { Width = 70, Height = 20 };
            Border second = new() { Width = 70, Height = 20 };
            panel.Children.Add(title);
            panel.Children.Add(first);
            panel.Children.Add(second);
            panel.Measure(new WpfSize(120, double.PositiveInfinity));
            panel.Arrange(new WpfRect(0, 0, 120, panel.DesiredSize.Height));
            Equal(64d, panel.DesiredSize.Height);
            Equal(40d, second.TranslatePoint(new WpfPoint(0, 0), panel).Y);
        });

        string root = FindProjectRoot();
        string editor = File.ReadAllText(Path.Combine(root, "src", "CustomTrigger",
            "RuleEditorWindow.xaml.cs"));
        string xaml = File.ReadAllText(Path.Combine(root, "src", "CustomTrigger",
            "RuleEditorWindow.xaml"));
        True(editor.Contains("AdaptiveChipPanel", StringComparison.Ordinal) &&
             editor.Contains("BlockTwoLineIndent", StringComparison.Ordinal) &&
             editor.Contains("BlockActionReserve", StringComparison.Ordinal),
            "Adaptive title/chip layout or the 48px action reserve is missing.");
        True(editor.Contains("FreezeDragRowHeights", StringComparison.Ordinal) &&
             editor.Contains("RebuildCanvas();", StringComparison.Ordinal) &&
             !editor.Contains("DoubleAnimation", StringComparison.Ordinal),
            "Drag heights must freeze and recompute without a height animation.");
        True(editor.Contains("FieldMaxHeight", StringComparison.Ordinal) &&
             editor.Contains("ScrollBarVisibility.Auto", StringComparison.Ordinal) &&
             editor.Contains("ParamsMaxHeight", StringComparison.Ordinal),
            "Block text fields and the parameter region need bounded internal scrolling.");
        True(editor.Contains("ToolTipService.SetShowOnDisabled", StringComparison.Ordinal) &&
             editor.Contains("IsEnabled = enabled", StringComparison.Ordinal) &&
             editor.Contains("Focusable = enabled", StringComparison.Ordinal) &&
             editor.Contains("目前沒有觸發器。請先選擇觸發器", StringComparison.Ordinal),
            "A04 must keep the disabled add affordance tooltip/screen-reader reason and a no-op click.");
        True(xaml.Contains("MinHeight=\"40\" MaxHeight=\"64\"", StringComparison.Ordinal) &&
             xaml.Contains("MaxHeight=\"{StaticResource ParamsMaxHeight}\"", StringComparison.Ordinal),
            "Trigger-row and trigger-parameter bounds are missing from XAML.");
        return Task.CompletedTask;
    }

    private static Task TestM15A44ToA45Async()
    {
        Rule rule = MinimalRule("r_keyboard_move");
        rule.Blocks =
        [
            Block("a", RuleTypes.Notify),
            Block("b", RuleTypes.Wait),
            Block("c", RuleTypes.Notify)
        ];
        BlockEditorModel model = new(rule);
        model.Select("b");
        KeyboardMoveResult movedUp =
            model.MoveSelectedByKeyboard(KeyboardMoveDirection.SiblingUp);
        True(movedUp.Changed && movedUp.Message.Contains("第 1 塊", StringComparison.Ordinal),
            "Alt+Up must move one sibling and announce its new position.");
        Equal("b,a,c", string.Join(",", rule.Blocks.Select(block => block.Id)));
        True(model.Undo(), "A keyboard move must create an undo entry.");
        Equal("a,b,c", string.Join(",", rule.Blocks.Select(block => block.Id)));
        model.Select("b");
        KeyboardMoveResult movedBackUp =
            model.MoveSelectedByKeyboard(KeyboardMoveDirection.SiblingUp);
        True(movedBackUp.Changed,
            "The test must first move B back to the first sibling before checking its boundary.");
        int undoBeforeBoundary = model.UndoCount;
        model.Select("b");
        KeyboardMoveResult boundary =
            model.MoveSelectedByKeyboard(KeyboardMoveDirection.SiblingUp);
        True(!boundary.Changed && boundary.Message.Contains("最上面", StringComparison.Ordinal),
            "The first sibling must expose a readable top-boundary reason.");
        Equal(undoBeforeBoundary, model.UndoCount);
        model.Select("c");
        int undoBeforeBottomBoundary = model.UndoCount;
        KeyboardMoveResult bottomBoundary =
            model.MoveSelectedByKeyboard(KeyboardMoveDirection.SiblingDown);
        True(!bottomBoundary.Changed &&
             bottomBoundary.Message.Contains("最下面", StringComparison.Ordinal),
            "The last sibling must expose a readable bottom-boundary reason.");
        Equal(undoBeforeBottomBoundary, model.UndoCount);

        StepDefinition container = Block("repeat", RuleTypes.Repeat);
        container.Body.Add(Block("existing", RuleTypes.Notify));
        rule.Blocks =
        [
            container,
            Block("candidate", RuleTypes.Wait)
        ];
        model.Select("candidate");
        int undoBeforeInto = model.UndoCount;
        KeyboardMoveResult into =
            model.MoveSelectedByKeyboard(KeyboardMoveDirection.IntoFollowingContainer);
        True(into.Changed && container.Body[^1].Id == "candidate",
            "Ctrl+Down must move into the following container as the last child.");
        Equal(1, BlockEditorModel.DepthOfBlock(rule.Blocks, container.Body[^1]));
        Equal(undoBeforeInto + 1, model.UndoCount);
        True(model.Undo(), "Ctrl+Down must create exactly one undo entry.");
        Equal(undoBeforeInto, model.UndoCount);
        Equal(2, rule.Blocks.Count);
        Equal("repeat,candidate",
            string.Join(",", rule.Blocks.Select(block => block.Id)));

        model.Select("candidate");
        int undoBeforeSecondInto = model.UndoCount;
        model.MoveSelectedByKeyboard(KeyboardMoveDirection.IntoFollowingContainer);
        Equal(undoBeforeSecondInto + 1, model.UndoCount);
        model.Select("candidate");
        int undoBeforeOut = model.UndoCount;
        KeyboardMoveResult outResult =
            model.MoveSelectedByKeyboard(KeyboardMoveDirection.OutOfContainer);
        True(outResult.Changed && rule.Blocks[1].Id == "candidate",
            "Ctrl+Up must move a child after its parent container.");
        Equal(undoBeforeOut + 1, model.UndoCount);
        True(model.Undo(), "Ctrl+Up must create exactly one undo entry.");
        Equal("candidate", container.Body[^1].Id);

        StepDefinition subtreeContainer = Block("subtree", RuleTypes.Repeat);
        subtreeContainer.Body.Add(Block("subtree-child", RuleTypes.Notify));
        rule.Blocks =
        [
            Block("before-subtree", RuleTypes.Notify),
            subtreeContainer,
            Block("after-subtree", RuleTypes.Notify)
        ];
        model.Select("subtree");
        KeyboardMoveResult subtreeMove =
            model.MoveSelectedByKeyboard(KeyboardMoveDirection.SiblingUp);
        True(subtreeMove.Changed && rule.Blocks[0].Id == "subtree" &&
             subtreeContainer.Body.Single().Id == "subtree-child",
            "Alt+Up must move a container with its complete subtree.");

        rule.Blocks = [subtreeContainer, Block("candidate", RuleTypes.Wait)];
        model.Select("candidate");
        KeyboardMoveResult intoAfterUndo = model.MoveSelectedByKeyboard(
            KeyboardMoveDirection.IntoFollowingContainer);
        True(intoAfterUndo.Changed && subtreeContainer.Body[^1].Id == "candidate",
            "Ctrl+Down must put a block immediately following a container into that container.");
        True(model.Undo(), "Ctrl+Down must create exactly one undo entry.");

        StepDefinition followingContainer = Block("following-container", RuleTypes.Repeat);
        rule.Blocks = [Block("before", RuleTypes.Notify), followingContainer];
        model.Select("before");
        KeyboardMoveResult noPrecedingContainer = model.MoveSelectedByKeyboard(
            KeyboardMoveDirection.IntoFollowingContainer);
        True(!noPrecedingContainer.Changed &&
             noPrecedingContainer.Message.Contains("上方沒有可放入的容器",
                 StringComparison.Ordinal),
            "Ctrl+Down must not treat the next sibling container as an upward container.");

        StepDefinition nested = Block("nested", RuleTypes.Repeat);
        StepDefinition cursor = nested;
        for (int index = 2; index <= 5; index++)
        {
            StepDefinition child = Block($"nested{index}", RuleTypes.Repeat);
            cursor.Body.Add(child);
            cursor = child;
        }
        StepDefinition depthFollowing = Block("depth-following", RuleTypes.Repeat);
        cursor.Body.Add(depthFollowing);
        cursor.Body.Add(Block("too-deep", RuleTypes.Wait));
        Rule depthRule = MinimalRule("r_depth_move");
        depthRule.Blocks.Add(nested);
        BlockEditorModel depthModel = new(depthRule);
        depthModel.Select("too-deep");
        KeyboardMoveResult tooDeep =
            depthModel.MoveSelectedByKeyboard(KeyboardMoveDirection.IntoFollowingContainer);
        True(!tooDeep.Changed && tooDeep.IsRejection &&
             tooDeep.Message.Contains("最多 5 層", StringComparison.Ordinal),
            "A move beyond depth five must be rejected with a visible reason.");

        Rule terminalRule = MinimalRule("r_terminal_move");
        terminalRule.Blocks.Add(Block("terminal-container", RuleTypes.Repeat));
        terminalRule.Blocks.Add(Block("lock", RuleTypes.LockScreen));
        BlockEditorModel terminalModel = new(terminalRule);
        terminalModel.Select("lock");
        KeyboardMoveResult terminal =
            terminalModel.MoveSelectedByKeyboard(KeyboardMoveDirection.IntoFollowingContainer);
        True(!terminal.Changed && terminal.Message.Contains("不能放進容器", StringComparison.Ordinal),
            "Lock/power must be rejected when keyboard-moving into a container.");

        string root = FindProjectRoot();
        string editor = File.ReadAllText(Path.Combine(root, "src", "CustomTrigger",
            "RuleEditorWindow.xaml.cs"));
        True(editor.Contains("KeyboardMoveDirection.IntoFollowingContainer", StringComparison.Ordinal) &&
             editor.Contains("KeyboardMoveDirection.OutOfContainer", StringComparison.Ordinal) &&
             editor.Contains("RaiseNotificationEvent", StringComparison.Ordinal) &&
             editor.Contains("ResolveKeyboardMoveDirection", StringComparison.Ordinal) &&
             editor.Contains("args.Key == Key.System ? args.SystemKey : args.Key",
                  StringComparison.Ordinal) &&
             editor.Contains("card.Focus();", StringComparison.Ordinal),
            "Keyboard move wiring, UIA announcement, or field/button key ownership is missing.");

        Equal(KeyboardMoveDirection.SiblingUp, RuleEditorWindow.ResolveKeyboardMoveDirection(
            Key.System, Key.Up, ModifierKeys.Alt));
        Equal(KeyboardMoveDirection.SiblingDown, RuleEditorWindow.ResolveKeyboardMoveDirection(
            Key.System, Key.Down, ModifierKeys.Alt));
        Equal(KeyboardMoveDirection.IntoFollowingContainer,
            RuleEditorWindow.ResolveKeyboardMoveDirection(
                Key.Down, Key.None, ModifierKeys.Control));
        Equal(KeyboardMoveDirection.OutOfContainer,
            RuleEditorWindow.ResolveKeyboardMoveDirection(
                Key.Up, Key.None, ModifierKeys.Control));
        True(RuleEditorWindow.ResolveKeyboardMoveDirection(
                 Key.Down, Key.None, ModifierKeys.None) is null,
            "An unmodified arrow must navigate rather than move.");
        True(RuleEditorWindow.ResolveKeyboardMoveDirection(
                 Key.Down, Key.None, ModifierKeys.Control | ModifierKeys.Alt) is null,
            "Ambiguous modifier combinations must not move a block.");
        RunOnSta(() =>
        {
            True(RuleEditorWindow.IsKeyboardMoveOwnedByFieldOrControl(
                     new System.Windows.Controls.TextBox()) &&
                 RuleEditorWindow.IsKeyboardMoveOwnedByFieldOrControl(
                     new System.Windows.Controls.ComboBox()) &&
                 RuleEditorWindow.IsKeyboardMoveOwnedByFieldOrControl(
                     new System.Windows.Controls.Button()),
                "Fields, controls, and chips/buttons must retain Alt/Ctrl arrow ownership.");
        });

        using TestArea area = new("rc6-v006-event-routing");
        using AppController controller = CreateRc4Controller(area, CaptureFixture.Rules());
        RunOnSta(() =>
        {
            EnsureTestApplication();
            Rule keyboardRule = CaptureFixture.Rules()[0].Clone();
            keyboardRule.Blocks =
            [
                Block("a", RuleTypes.Notify),
                Block("b", RuleTypes.Wait),
                Block("c", RuleTypes.Notify)
            ];
            RuleEditorWindow window = new(controller, keyboardRule);
            True(!window.IsDirty, "Opening the editor must start clean.");
            KeyboardMoveResult routedMove =
                window.ExecuteSelectedKeyboardMove(KeyboardMoveDirection.SiblingDown);
            True(routedMove.Changed && window.IsDirty && window.UndoCount == 1,
                "One routed key must perform exactly one move and mark the editor dirty.");
            KeyboardMoveResult routedUndo =
                window.ExecuteSelectedKeyboardMove(KeyboardMoveDirection.SiblingUp);
            True(routedUndo.Changed && window.UndoCount == 2,
                "Each routed movement must add exactly one undo snapshot.");
            window.Close();
        });
        return Task.CompletedTask;
    }

    private static Task TestM15A46Async()
    {
        RunOnSta(() =>
        {
            ScrollableCard card = new();
            AutomationPeer peer = UIElementAutomationPeer.CreatePeerForElement(card);
            True(peer.GetPattern(PatternInterface.ScrollItem) is IScrollItemProvider,
                "Rule and block cards must expose the real WPF ScrollItemPattern peer.");
            True(peer.GetPattern(PatternInterface.Invoke) is IInvokeProvider,
                "Adaptive block summaries must expose the InvokePattern used by the drag verifier.");
        });

        string root = FindProjectRoot();
        string mainXaml = File.ReadAllText(Path.Combine(root, "src", "CustomTrigger",
            "MainWindow.xaml"));
        string mainCode = File.ReadAllText(Path.Combine(root, "src", "CustomTrigger",
            "MainWindow.xaml.cs"));
        string editorXaml = File.ReadAllText(Path.Combine(root, "src", "CustomTrigger",
            "RuleEditorWindow.xaml"));
        string editorCode = File.ReadAllText(Path.Combine(root, "src", "CustomTrigger",
            "RuleEditorWindow.xaml.cs"));
        True(mainXaml.Contains("VirtualizingPanel.IsVirtualizing=\"False\"",
                 StringComparison.Ordinal) &&
             editorXaml.Contains("VirtualizingPanel.IsVirtualizing=\"False\"",
                 StringComparison.Ordinal),
            "Main rules and editor blocks must remain non-virtualized within the 100-item cap.");
        True(mainXaml.Contains("AutomationProperties.AutomationId=\"Main.Search\"",
                 StringComparison.Ordinal) &&
             mainCode.Contains("RuleSearch_PreviewKeyDown", StringComparison.Ordinal) &&
             mainCode.Contains("FocusRuleCard(0)", StringComparison.Ordinal) &&
             mainCode.Contains("System.Windows.Input.Key.End", StringComparison.Ordinal),
            "Search Down+Enter and card arrows/Home/End navigation are incomplete.");
        True(editorCode.Contains("SelectDocumentBlock(1)", StringComparison.Ordinal) &&
             editorCode.Contains("SelectDocumentBlockToBoundary", StringComparison.Ordinal) &&
             editorCode.Contains("RenderedBlockCount", StringComparison.Ordinal),
            "The editor must navigate all realized blocks and expose the realized count.");
        True(editorCode.Contains("AutomationProperties.SetAutomationId(handle, $\"Block.{block.Id}.Grip\")",
                StringComparison.Ordinal),
            "Every block grip must expose a stable AutomationId.");
        True(editorXaml.Contains("AutomationProperties.AutomationId=\"Editor.Save\"",
                 StringComparison.Ordinal) &&
             editorXaml.Contains("AutomationProperties.AutomationId=\"Editor.Validate\"",
                 StringComparison.Ordinal) &&
             editorXaml.Contains("AutomationProperties.AutomationId=\"Editor.Test\"",
                 StringComparison.Ordinal) &&
             editorXaml.Contains("AutomationProperties.AutomationId=\"Editor.Trigger\"",
                 StringComparison.Ordinal),
            "Established editor automation IDs must remain stable.");
        return Task.CompletedTask;
    }

    private static Task TestM15A47ToA57Async()
    {
        string root = FindProjectRoot();
        string tokens = File.ReadAllText(Path.Combine(root, "src", "CustomTrigger",
            "Themes", "SemanticTokens.xaml"));
        string main = File.ReadAllText(Path.Combine(root, "src", "CustomTrigger",
            "MainWindow.xaml.cs"));
        string editor = File.ReadAllText(Path.Combine(root, "src", "CustomTrigger",
            "RuleEditorWindow.xaml.cs"));
        string editorXaml = File.ReadAllText(Path.Combine(root, "src", "CustomTrigger",
            "RuleEditorWindow.xaml"));

        string[] stateColors =
        [
            "#FFF7F8FB", "#FFEEF1F6", "#FFF1F3F7", "#FFE9EDF3", "#FFD3D9E3",
            "#FFFCFDFF", "#FFF7F9FC", "#FFEEF2F8", "#FFD9DFE9", "#FFE6EBF3",
            "#FFF9FAFC", "#FFF3F5F9", "#FFC9CFDA", "#FFAEB6C4", "#FF98A2B3"
        ];
        foreach (string color in stateColors)
        {
            True(tokens.Contains(color, StringComparison.Ordinal),
                $"Missing A47/A48 interaction color {color}.");
        }
        True(tokens.Contains("Property=\"Width\" Value=\"8\"", StringComparison.Ordinal) &&
             tokens.Contains("Property=\"MinHeight\" Value=\"32\"", StringComparison.Ordinal) &&
             tokens.Contains("ui:MotionBehavior.ButtonPressEnabled", StringComparison.Ordinal) &&
             tokens.Contains("Margin=\"-2\"", StringComparison.Ordinal),
            "Scrollbar, shared press behavior, or keyboard focus ring tokens are incomplete.");

        MotionTimings standard = MotionTimings.Standard;
        Equal(TimeSpan.FromMilliseconds(120), standard.Hover);
        Equal(TimeSpan.FromMilliseconds(80), standard.Press);
        Equal(TimeSpan.FromMilliseconds(140), standard.ChipOpen);
        Equal(TimeSpan.FromMilliseconds(120), standard.ChipClose);
        Equal(TimeSpan.FromMilliseconds(180), standard.PanelOpen);
        Equal(TimeSpan.FromMilliseconds(120), standard.PanelClose);
        Equal(TimeSpan.FromMilliseconds(160), standard.ToastIn);
        Equal(TimeSpan.FromMilliseconds(120), standard.ToastOut);
        Equal(TimeSpan.FromMilliseconds(2600), MotionPreferences.ToastDuration);

        string? previous = Environment.GetEnvironmentVariable("CUSTOMTRIGGER_REDUCE_MOTION");
        try
        {
            Environment.SetEnvironmentVariable("CUSTOMTRIGGER_REDUCE_MOTION", "1");
            True(MotionPreferences.Reduced, "The reduced-motion override must be active.");
            MotionTimings reduced = MotionPreferences.Timings;
            True(new[]
                {
                    reduced.Hover, reduced.Press, reduced.Release, reduced.ChipOpen,
                    reduced.ChipClose, reduced.PanelOpen, reduced.PanelClose,
                    reduced.ToastIn, reduced.ToastOut, reduced.StatusChange
                }.All(duration => duration == TimeSpan.Zero),
                "Reduced motion must force every transition to zero.");
        }
        finally
        {
            Environment.SetEnvironmentVariable("CUSTOMTRIGGER_REDUCE_MOTION", previous);
        }

        Equal(5, RuleVisualPalette.Accents.Count);
        Equal("blue,cyan,purple,amber,green",
            string.Join(",", RuleVisualPalette.Accents.Select(accent => accent.Name)));
        RuleAccent blue = RuleVisualPalette.Accents[0];
        Equal("#FF2563EB", blue.Foreground.ToString());
        Equal("#FFEAF1FF", blue.TintStart.ToString());
        Equal("#FFF8FBFF", blue.TintEnd.ToString());
        RunOnSta(() =>
        {
            var gradient = RuleVisualPalette.Gradient(blue);
            Equal(new WpfPoint(0, 0), gradient.StartPoint);
            Equal(new WpfPoint(1, 1), gradient.EndPoint);
        });

        True(main.Contains("RuleVisualPalette.Gradient", StringComparison.Ordinal) &&
             main.Contains("MotionBehavior.AnimateCardLift", StringComparison.Ordinal) &&
             main.Contains("MotionPreferences.Timings.StatusChange", StringComparison.Ordinal),
            "Per-rule card gradients, hover lift, or status-pill fade are missing.");
        True(editor.Contains("timings.ChipOpen", StringComparison.Ordinal) &&
             editor.Contains("closeTimings.ChipClose", StringComparison.Ordinal) &&
             editor.Contains("AnimatePlusPanelOpen", StringComparison.Ordinal) &&
             editor.Contains("MotionPreferences.ToastDuration", StringComparison.Ordinal) &&
             editor.Contains("StrokeDashArray = new DoubleCollection([2, 2])",
                 StringComparison.Ordinal) &&
             editor.Contains("source.Opacity = 0.4", StringComparison.Ordinal),
            "Chip panel, plus panel, toast, or drag microinteraction wiring is incomplete.");
        True(editorXaml.Contains("Height=\"40\" MaxWidth=\"480.0\"",
                 StringComparison.Ordinal) ||
             editorXaml.Contains("Height=\"40\" MaxWidth=\"480\"", StringComparison.Ordinal) ||
             editorXaml.Contains("Height=\"40\" MaxWidth=\"480\"", StringComparison.Ordinal),
            "Toast bounds must be 40px high and at most 480px wide.");
        True(editorXaml.Contains("Opacity=\"0.6\"", StringComparison.Ordinal) &&
             editorXaml.Contains("ScaleX=\"1.01\"", StringComparison.Ordinal) &&
             editorXaml.Contains("Background=\"#570F172A\"", StringComparison.Ordinal),
            "Drag ghost or plus-panel scrim values are incomplete.");
        True(!Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs",
                 SearchOption.AllDirectories)
             .Select(File.ReadAllText)
             .Any(text => text.Contains("Febucci", StringComparison.OrdinalIgnoreCase) ||
                          text.Contains("MahApps", StringComparison.OrdinalIgnoreCase)),
            "Third-party animation libraries are not allowed.");
        return Task.CompletedTask;
    }
}
