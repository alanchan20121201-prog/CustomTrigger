using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using CustomTrigger.Editing;
using CustomTrigger.Models;
using CustomTrigger.Services;
using CustomTrigger.UI;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;
using WpfSize = System.Windows.Size;

namespace CustomTrigger.Tests;

internal static partial class Program
{
    private static Task TestRc10A32ChipWidthAsync()
    {
        Equal(638d, M15DesignSystem.ChipLineCapacity);

        using TestArea area = new("rc10-a32");
        using AppController controller = CreateRc4Controller(area, CaptureFixture.Rules());
        RunOnSta(() =>
        {
            EnsureTestApplication();

            Rule shortRule = CaptureFixture.Rules()[0].Clone();
            shortRule.Blocks = [Block("three_short_chips", RuleTypes.Notify)];
            RuleEditorWindow shortWindow = new(controller, shortRule);
            FrameworkElement shortRoot = (FrameworkElement)shortWindow.Content;
            LayoutAt(shortRoot, 900, 600);
            ScrollableCard shortCard = Card(shortRoot, "three_short_chips");
            Equal(40d, shortCard.ActualHeight);

            AdaptiveChipPanel measured = new() { Width = 638 };
            TextBlock measuredTitle = new() { Text = "N", Width = 0 };
            measured.Children.Add(measuredTitle);
            for (int index = 0; index < 3; index++)
            {
                measured.Children.Add(new Border { Width = 220, Height = 20 });
            }
            measured.Measure(new WpfSize(638, double.PositiveInfinity));
            measured.Arrange(new WpfRect(0, 0, 638,
                measured.DesiredSize.Height));
            Equal(64d, measured.DesiredSize.Height);

            AdaptiveChipPanel overflow = new() { Width = 638 };
            overflow.Children.Add(new TextBlock { Text = "N", Width = 0 });
            overflow.EnableOverflowIndicator();
            for (int index = 0; index < 10; index++)
            {
                overflow.Children.Add(new Border { Width = 200, Height = 20 });
            }
            overflow.Measure(new WpfSize(638, double.PositiveInfinity));
            overflow.Arrange(new WpfRect(0, 0, 638,
                overflow.DesiredSize.Height));
            Equal(64d, overflow.DesiredSize.Height);
            True(overflow.OverflowCount > 0 &&
                 overflow.OverflowText.StartsWith("+", StringComparison.Ordinal),
                $"Overflow must stay on the second line and expose +N; " +
                $"count={overflow.OverflowCount}, text='{overflow.OverflowText}', " +
                $"children={overflow.Children.Count}.");
            Border overflowChip = overflow.Children.OfType<Border>()
                .Single(child => Equals(child.Tag, "BlockChipOverflow"));
            Equal(Visibility.Visible, overflowChip.Visibility);
            True(double.IsFinite(overflowChip.TranslatePoint(
                     new WpfPoint(0, 0), overflow).X),
                "The +N chip must have finite measured geometry.");

            shortWindow.Close();
        });
        return Task.CompletedTask;
    }

    private static Task TestRc10FocusAndContainerEventsAsync()
    {
        using TestArea area = new("rc10-a45-focus");
        using AppController controller = CreateRc4Controller(area, CaptureFixture.Rules());
        RunOnSta(() =>
        {
            EnsureTestApplication();

            Rule nestedRule = SixLevelRule();
            RuleEditorWindow nestedWindow = new(controller, nestedRule);
            FrameworkElement nestedRoot = (FrameworkElement)nestedWindow.Content;
            nestedWindow.RevealAndFocusBlock("level_5");
            nestedWindow.RevealAndFocusBlock("level_0");
            LayoutAt(nestedRoot, 900, 600);
            ScrollableCard depthFive = Card(nestedRoot, "level_5");
            AutomationPeer depthPeer = UIElementAutomationPeer.CreatePeerForElement(depthFive);
            Equal(AutomationControlType.ListItem, depthPeer.GetAutomationControlType());
            True(depthPeer.IsKeyboardFocusable(),
                "The realized fifth-level block card must be a keyboard-focusable UIA element.");
            True(depthPeer.GetPattern(PatternInterface.Invoke) is IInvokeProvider &&
                 depthPeer.GetPattern(PatternInterface.ScrollItem) is IScrollItemProvider,
                "The block card peer must expose Invoke and ScrollItem.");

            int rebuilds = nestedWindow.CanvasRebuildCount;
            depthPeer.SetFocus();
            Equal("level_5", nestedWindow.LastFocusRequestedBlockId);
            Equal("level_5", nestedWindow.SelectedBlockId);
            Equal(rebuilds, nestedWindow.CanvasRebuildCount);
            Equal("level_5", AutomationProperties.GetAutomationId(depthFive)
                .Replace("Block.", "", StringComparison.Ordinal));

            Rule containerRule = CaptureFixture.Rules()[0].Clone();
            StepDefinition container = Block("c1", RuleTypes.Repeat);
            containerRule.Blocks = [container, Block("m1", RuleTypes.Wait)];
            RuleEditorWindow containerWindow = new(controller, containerRule);
            FrameworkElement containerRoot = (FrameworkElement)containerWindow.Content;
            LayoutAt(containerRoot, 900, 600);
            ScrollableCard m1 = Card(containerRoot, "m1");
            UIElementAutomationPeer.CreatePeerForElement(m1).SetFocus();
            Equal("m1", containerWindow.SelectedBlockId);

            KeyboardMoveResult into = containerWindow.ExecuteSelectedKeyboardMove(
                KeyboardMoveDirection.IntoFollowingContainer);
            DrainDispatcher(containerWindow.Dispatcher);
            LayoutAt(containerRoot, 900, 600);
            StepDefinition movedContainer = BlockEditorModel.FindBlock(
                containerWindow.DraftRule.Blocks, "c1")!;
            True(into.Changed && movedContainer.Body.Single().Id == "m1" &&
                 containerWindow.LastFocusRequestedBlockId == "m1",
                "The focused m1 event path must enter c1 and retain its modeled focus target.");

            m1 = Card(containerRoot, "m1");
            UIElementAutomationPeer.CreatePeerForElement(m1).SetFocus();
            KeyboardMoveResult outOf = containerWindow.ExecuteSelectedKeyboardMove(
                KeyboardMoveDirection.OutOfContainer);
            DrainDispatcher(containerWindow.Dispatcher);
            LayoutAt(containerRoot, 900, 600);
            True(outOf.Changed && containerRule.Blocks.Count == 2 &&
                 containerRule.Blocks[1].Id == "m1" &&
                 containerWindow.SelectedBlockId == "m1",
                "The focused m1 event path must exit c1 as its following sibling.");

            containerWindow.Close();
            nestedWindow.Close();
        });
        return Task.CompletedTask;
    }

    private static Task TestRc10MainRuleCardsAsync()
    {
        List<Rule> rules = [];
        for (int index = 0; index < 100; index++)
        {
            Rule rule = CaptureFixture.Rules()[0].Clone();
            rule.Id = $"rule_{index:000}";
            rule.Name = $"Rule {index:000}";
            rules.Add(rule);
        }

        using TestArea area = new("rc10-a46-rules");
        using AppController controller = CreateRc4Controller(area, rules);
        RunOnSta(() =>
        {
            EnsureTestApplication();
            MainWindow window = new(controller);
            FrameworkElement root = (FrameworkElement)window.Content;
            LayoutAt(root, 1180, 760);
            DrainDispatcher(window.Dispatcher);
            LayoutAt(root, 1180, 760);

            Equal(100, window.RenderedRuleCount);
            Equal(100, window.RuleCardsSnapshot.Count);
            ScrollableCard last = window.RuleCardsSnapshot[^1];
            AutomationPeer peer = UIElementAutomationPeer.CreatePeerForElement(last);
            Equal(AutomationControlType.ListItem, peer.GetAutomationControlType());
            Equal("RuleCard.rule_099", peer.GetAutomationId());
            True(!string.IsNullOrWhiteSpace(peer.GetName()),
                "Each main-window rule card must retain a stable accessible name.");
            IInvokeProvider invoke = peer.GetPattern(PatternInterface.Invoke)
                as IInvokeProvider ?? throw new InvalidOperationException(
                    "Main rule cards must expose InvokePattern.");
            IScrollItemProvider scroll = peer.GetPattern(PatternInterface.ScrollItem)
                as IScrollItemProvider ?? throw new InvalidOperationException(
                    "Main rule cards must expose ScrollItemPattern.");
            scroll.ScrollIntoView();
            DrainDispatcher(window.Dispatcher);
            LayoutAt(root, 1180, 760);
            WpfRect bounds = peer.GetBoundingRectangle();
            True(double.IsFinite(bounds.X) && double.IsFinite(bounds.Y) &&
                 double.IsFinite(bounds.Width) && double.IsFinite(bounds.Height) &&
                 bounds.Width > 0 && bounds.Height > 0,
                $"The 100th non-virtualized rule peer must retain finite bounds {bounds}.");

            Equal(0, MainWindow.GetRuleCardNavigationDestination(
                1, System.Windows.Input.Key.Left, 100, 3));
            Equal(2, MainWindow.GetRuleCardNavigationDestination(
                1, System.Windows.Input.Key.Right, 100, 3));
            Equal(0, MainWindow.GetRuleCardNavigationDestination(
                3, System.Windows.Input.Key.Up, 100, 3));
            Equal(4, MainWindow.GetRuleCardNavigationDestination(
                1, System.Windows.Input.Key.Down, 100, 3));
            Equal(0, MainWindow.GetRuleCardNavigationDestination(
                55, System.Windows.Input.Key.Home, 100, 3));
            Equal(99, MainWindow.GetRuleCardNavigationDestination(
                0, System.Windows.Input.Key.End, 100, 3));
            True(window.NavigateRuleCards(0, System.Windows.Input.Key.End),
                "End must navigate to the final realized rule card.");
            Equal(99, window.LastRuleCardNavigationIndex);
            Equal("rule_099", last.Tag);

            string? openedRuleId = null;
            window.EditorFactory = (rule, _) =>
            {
                openedRuleId = rule.Id;
                return null;
            };
            True(window.TryOpenRuleCardFromKeyboard(last,
                     System.Windows.Input.Key.Enter),
                "Enter on the final rule card must invoke its editor action.");
            Equal("rule_099", openedRuleId);
            invoke.Invoke();
            Equal("rule_099", openedRuleId);

            window.AllowClose();
            window.Close();
        });
        return Task.CompletedTask;
    }
}
