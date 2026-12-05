using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CustomTrigger.Editing;
using CustomTrigger.Models;
using CustomTrigger.Services;
using CustomTrigger.UI;
using WpfApplication = System.Windows.Application;
using WpfButton = System.Windows.Controls.Button;
using WpfColor = System.Windows.Media.Color;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;
using WpfSize = System.Windows.Size;
using WpfTextBox = System.Windows.Controls.TextBox;
using WpfToolTip = System.Windows.Controls.ToolTip;

namespace CustomTrigger.Tests;

internal static partial class Program
{
    private static Task TestRc9LayoutAndAccessibilityAsync()
    {
        Equal(32d, M15DesignSystem.MinimumHitTarget);
        Equal(360d, M15DesignSystem.ToolTipMaxWidth);
        Equal(6, M15DesignSystem.LayerCount(SixLevelRule().Blocks, "level_5"));

        using TestArea area = new("rc9-layout");
        using AppController controller = CreateRc4Controller(area, CaptureFixture.Rules());
        RunOnSta(() =>
        {
            EnsureTestApplication();

            Rule rowsRule = CaptureFixture.Rules()[0].Clone();
            rowsRule.Blocks =
            [
                Block("row_selected", RuleTypes.Wait),
                Block("row_plain", RuleTypes.Wait)
            ];
            RuleEditorWindow rows = new(controller, rowsRule);
            FrameworkElement rowsRoot = (FrameworkElement)rows.Content;
            LayoutAt(rowsRoot, 900, 600);
            DrainDispatcher(rows.Dispatcher);
            LayoutAt(rowsRoot, 900, 600);
            Equal(40d, rows.TriggerRow.ActualHeight);
            ScrollableCard selectedRow = Card(rowsRoot, "row_selected");
            ScrollableCard plainRow = Card(rowsRoot, "row_plain");
            Equal(40d, selectedRow.ActualHeight);
            Equal(40d, plainRow.ActualHeight);
            Equal(0d, selectedRow.BorderThickness.Left);
            Equal(0d, plainRow.BorderThickness.Left);

            Border chipTarget = VisualDescendants<Border>(selectedRow)
                .Single(candidate => Equals(candidate.Tag, "BlockParameterChip"));
            Border chipVisual = VisualDescendants<Border>(chipTarget)
                .Single(candidate => Equals(candidate.Tag, "BlockParameterChipVisual"));
            Equal(32d, chipTarget.ActualHeight);
            True(chipTarget.ActualWidth >= 32d,
                "A chip hit target must be at least 32 DIP wide.");
            Equal(20d, chipVisual.ActualHeight);

            WpfButton plus = VisualDescendants<WpfButton>(selectedRow).Single(candidate =>
                AutomationProperties.GetAutomationId(candidate) == "Block.row_selected.Add");
            WpfButton more = VisualDescendants<WpfButton>(selectedRow).Single(candidate =>
                AutomationProperties.GetAutomationId(candidate) == "Block.row_selected.More");
            Equal(32d, plus.ActualHeight);
            Equal(32d, plus.ActualWidth);
            Equal(32d, more.ActualHeight);
            Equal(32d, more.ActualWidth);
            True(VisualDescendants<Border>(plus).Any(candidate =>
                     Math.Abs(candidate.ActualWidth - 24) < 0.01 &&
                     Math.Abs(candidate.ActualHeight - 24) < 0.01),
                "Mini icon targets must retain a 24-DIP visual chrome.");

            Rule wrappedRule = CaptureFixture.Rules()[0].Clone();
            wrappedRule.Blocks = [Block("wrapped_notify", RuleTypes.Notify)];
            RuleEditorWindow wrapped = new(controller, wrappedRule);
            FrameworkElement wrappedRoot = (FrameworkElement)wrapped.Content;
            LayoutAt(wrappedRoot, 900, 600);
            Equal(40d, Card(wrappedRoot, "wrapped_notify").ActualHeight);

            Rule pathRule = CaptureFixture.Rules()[0].Clone();
            StepDefinition pathBlock = Block("path_block", RuleTypes.OpenFolder);
            string longPath = @"C:\" + string.Join(@"\",
                Enumerable.Repeat("long-path-segment", 30));
            pathBlock.Params["path"] = longPath;
            pathRule.Blocks = [pathBlock];
            RuleEditorWindow path = new(controller, pathRule);
            path.PrepareCaptureState(pathBlock.Id, openTriggerParameters: false);
            FrameworkElement pathRoot = (FrameworkElement)path.Content;
            LayoutAt(pathRoot, 900, 600);
            WpfTextBox pathField = VisualDescendants<WpfTextBox>(pathRoot)
                .Single(candidate => candidate.Text == longPath);
            True(pathField.AcceptsReturn &&
                 pathField.TextWrapping == TextWrapping.Wrap &&
                 pathField.VerticalScrollBarVisibility == ScrollBarVisibility.Auto &&
                 pathField.VerticalContentAlignment == VerticalAlignment.Top &&
                 pathField.MinHeight == 32 &&
                 pathField.MaxHeight == 96 &&
                 pathField.ActualHeight >= 32 &&
                 pathField.ActualHeight <= 96,
                "Path fields must use the established bounded multiline behavior.");

            Style toolTipStyle = (Style)WpfApplication.Current.FindResource(typeof(WpfToolTip));
            True(toolTipStyle.Setters.OfType<Setter>().Any(setter =>
                     setter.Property == FrameworkElement.MaxWidthProperty &&
                     Equals(setter.Value, 360d)),
                "The global tooltip width must be clamped to 360 DIP.");
            True(toolTipStyle.Setters.OfType<Setter>().Any(setter =>
                     setter.Property == WpfToolTip.PlacementProperty &&
                     Equals(setter.Value, System.Windows.Controls.Primitives.PlacementMode.Mouse)),
                "Tooltips must use WPF's screen-constrained mouse placement.");
            True(WpfApplication.Current.FindResource("WrappedToolTipTemplate") is DataTemplate,
                "Tooltip text must be rendered through a wrapping template.");
            WpfColor warningTint =
                (WpfColor)WpfApplication.Current.FindResource("WarningTintColor");
            Equal(WpfColor.FromArgb(0xFF, 0xFD, 0xF3, 0xE4), warningTint);

            path.Close();
            wrapped.Close();
            rows.Close();
        });
        return Task.CompletedTask;
    }

    private static Task TestRc9DepthAndFocusAsync()
    {
        Rule insertionRule = SixLevelRule();
        BlockEditorModel insertionModel = new(insertionRule);
        Equal(5, BlockEditorModel.DepthOfBlock(insertionRule.Blocks,
            BlockEditorModel.FindBlock(insertionRule.Blocks, "level_5")!));
        BlockDropTarget fifthLevel =
            new(new BlockSequenceAddress("level_4", BlockSequenceKind.Body), 1);
        True(insertionModel.InsertFromPalette(RuleTypes.Wait, fifthLevel),
            "The model must accept insertion at the fifth nested block level.");
        StepDefinition inserted = BlockEditorModel.FindBlock(insertionRule.Blocks,
            insertionModel.SelectedBlockId!)!;
        Equal(5, BlockEditorModel.DepthOfBlock(insertionRule.Blocks, inserted));
        True(RuleValidator.Validate(insertionRule).IsValid,
            "A valid six-level chain must pass model and rule validation.");

        BlockDropTarget sixthLevel =
            new(new BlockSequenceAddress("level_5", BlockSequenceKind.Body), 0);
        True(!insertionModel.InsertFromPalette(RuleTypes.Wait, sixthLevel),
            "The model must reject insertion below the fifth nested block level.");

        using TestArea area = new("rc9-depth-focus");
        using AppController controller = CreateRc4Controller(area, CaptureFixture.Rules());
        RunOnSta(() =>
        {
            EnsureTestApplication();
            Rule rule = SixLevelRule();
            RuleEditorWindow window = new(controller, rule);
            FrameworkElement root = (FrameworkElement)window.Content;
            window.RevealAndFocusBlock("level_5");
            LayoutAt(root, 900, 600);
            DrainDispatcher(window.Dispatcher);
            LayoutAt(root, 900, 600);

            ScrollableCard deepest = Card(root, "level_5");
            AutomationPeer peer = UIElementAutomationPeer.CreatePeerForElement(deepest);
            True(peer.GetPattern(PatternInterface.ScrollItem) is IScrollItemProvider,
                "The realized fifth-level card must expose ScrollItem into the live Scroller.");
            ((IScrollItemProvider)peer.GetPattern(PatternInterface.ScrollItem)!).ScrollIntoView();
            True(deepest.ActualHeight > 0 && deepest.ActualWidth > 0,
                "Scroller reveal must operate on a finite fifth-level card.");
            Equal("level_5", window.SelectedBlockId);
            Equal(6, M15DesignSystem.LayerCount(rule.Blocks, window.SelectedBlockId));

            Rule focusRule = CaptureFixture.Rules()[0].Clone();
            StepDefinition container = Block("focus_container", RuleTypes.Repeat);
            focusRule.Blocks = [container, Block("focus_candidate", RuleTypes.Wait)];
            RuleEditorWindow focusWindow = new(controller, focusRule);
            FrameworkElement focusRoot = (FrameworkElement)focusWindow.Content;
            focusWindow.RevealAndFocusBlock("focus_candidate");
            LayoutAt(focusRoot, 900, 600);
            KeyboardMoveResult moved = focusWindow.ExecuteSelectedKeyboardMove(
                KeyboardMoveDirection.IntoFollowingContainer);
            DrainDispatcher(focusWindow.Dispatcher);
            LayoutAt(focusRoot, 900, 600);
            True(moved.Changed &&
                 focusWindow.DraftRule.Blocks[0].Body.Single().Id == "focus_candidate",
                "The focus test must move the candidate into the collapsed container.");
            ScrollableCard restored = Card(focusRoot, "focus_candidate");
            True(restored.ActualWidth > 0 && restored.ActualHeight > 0 &&
                 focusWindow.SelectedBlockId == "focus_candidate",
                "Focus recovery must reveal the moved peer instead of dropping focus into a collapsed branch.");

            focusWindow.Close();
            window.Close();
        });
        return Task.CompletedTask;
    }

    private static Task TestRc9OuterFrameIndentAsync()
    {
        using TestArea area = new("rc9-indent");
        using AppController controller = CreateRc4Controller(area, CaptureFixture.Rules());
        RunOnSta(() =>
        {
            EnsureTestApplication();
            Rule rule = SixLevelRule();
            RuleEditorWindow window = new(controller, rule);
            FrameworkElement root = (FrameworkElement)window.Content;
            window.RevealAndFocusBlock("level_5");
            LayoutAt(root, 900, 600);
            DrainDispatcher(window.Dispatcher);
            LayoutAt(root, 900, 600);

            for (int level = 1; level <= 5; level++)
            {
                ScrollableCard parent = Card(root, $"level_{level - 1}");
                ScrollableCard child = Card(root, $"level_{level}");
                double parentLeft = parent.TransformToAncestor(root)
                    .Transform(new WpfPoint(0, 0)).X;
                double childLeft = child.TransformToAncestor(root)
                    .Transform(new WpfPoint(0, 0)).X;
                double difference = childLeft - parentLeft;
                True(Math.Abs(difference - 16) < 0.01,
                    $"Outer-frame child indentation at level {level} must be exactly " +
                    $"16 DIP; measured {difference:F2}; parent-x={parentLeft:F2}, " +
                    $"child-x={childLeft:F2}, parent-width={parent.ActualWidth:F2}, " +
                    $"child-width={child.ActualWidth:F2}.");
            }
            window.Close();
        });
        return Task.CompletedTask;
    }

    private static Rule SixLevelRule()
    {
        Rule rule = CaptureFixture.Rules()[0].Clone();
        StepDefinition root = Block("level_0", RuleTypes.Repeat);
        StepDefinition cursor = root;
        for (int level = 1; level <= 5; level++)
        {
            StepDefinition child = Block($"level_{level}", RuleTypes.Repeat);
            cursor.Body.Add(child);
            cursor = child;
        }
        rule.Blocks = [root];
        return rule;
    }

    private static ScrollableCard Card(DependencyObject root, string id) =>
        VisualDescendants<ScrollableCard>(root).Single(card =>
            AutomationProperties.GetAutomationId(card) == $"Block.{id}");

    private static void LayoutAt(FrameworkElement root, double width, double height)
    {
        root.Measure(new WpfSize(width, height));
        root.Arrange(new WpfRect(0, 0, width, height));
        root.UpdateLayout();
    }
}
