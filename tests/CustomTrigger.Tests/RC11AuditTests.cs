using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using CustomTrigger.Models;
using CustomTrigger.Services;
using CustomTrigger.UI;

namespace CustomTrigger.Tests;

internal static partial class Program
{
    private static Task TestRc11MainRuleCardPeerProductionAsync()
    {
        List<Rule> rules = [];
        for (int index = 0; index < 100; index++)
        {
            Rule rule = CaptureFixture.Rules()[0].Clone();
            rule.Id = $"rule_{index:000}";
            rule.Name = $"Rule {index:000}";
            rules.Add(rule);
        }

        using TestArea area = new("rc11-a46-rules");
        using AppController controller = CreateRc4Controller(area, rules);
        RunOnSta(() =>
        {
            EnsureTestApplication();
            MainWindow window = new(controller);
            FrameworkElement root = (FrameworkElement)window.Content;
            LayoutAt(root, 1180, 760);
            DrainDispatcher(window.Dispatcher);
            LayoutAt(root, 1180, 760);

            AutomationPeer rulesPeer = window.RuleCardsPeer;
            Equal(AutomationControlType.List,
                rulesPeer.GetAutomationControlType());
            List<AutomationPeer> cardPeers = rulesPeer.GetChildren() ?? [];
            Equal(100, cardPeers.Count);
            AutomationPeer last = cardPeers[^1];
            Equal("RuleCard.rule_099", last.GetAutomationId());
            Equal(AutomationControlType.ListItem,
                last.GetAutomationControlType());
            True(last.GetPattern(PatternInterface.Invoke) is IInvokeProvider,
                "The production rule-list peer must expose the card Invoke pattern.");
            True(last.GetPattern(PatternInterface.ScrollItem) is IScrollItemProvider,
                "The production rule-list peer must expose the card ScrollItem pattern.");
            True(cardPeers.All(peer =>
                    peer.GetAutomationControlType() == AutomationControlType.ListItem),
                "The production rule list must not substitute DataItem peers for cards.");

            last.SetFocus();
            Equal(99, window.LastRuleCardNavigationIndex);
            True(window.HandleRuleCardKey(
                    window.RuleCardsSnapshot[96], System.Windows.Input.Key.Down),
                "The rule-list preview route must own Down from the final row.");
            Equal(99, window.LastRuleCardNavigationIndex);
            True(window.HandleRuleCardKey(
                    window.RuleCardsSnapshot[99], System.Windows.Input.Key.Down),
                "Down at the final card boundary must stay handled by the rule list.");
            Equal(99, window.LastRuleCardNavigationIndex);

            window.AllowClose();
            window.Close();
        });
        return Task.CompletedTask;
    }
}
