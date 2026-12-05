using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;

namespace CustomTrigger.UI;

/// <summary>
/// A realized WPF card whose production automation peer exposes the standard
/// ScrollItem pattern so assistive technology can request BringIntoView.
/// </summary>
public sealed class ScrollableCard : Border
{
    protected override AutomationPeer OnCreateAutomationPeer() =>
        new ScrollableCardAutomationPeer(this);

    private sealed class ScrollableCardAutomationPeer(ScrollableCard owner)
        : FrameworkElementAutomationPeer(owner), IScrollItemProvider
    {
        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.ScrollItem
                ? this
                : base.GetPattern(patternInterface);

        public void ScrollIntoView() => ((FrameworkElement)Owner).BringIntoView();
    }
}
