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
    public event EventHandler? InvokeRequested;

    protected override AutomationPeer OnCreateAutomationPeer() =>
        new ScrollableCardAutomationPeer(this);

    internal void RequestInvoke() => InvokeRequested?.Invoke(this, EventArgs.Empty);

    private sealed class ScrollableCardAutomationPeer(ScrollableCard owner)
        : FrameworkElementAutomationPeer(owner), IScrollItemProvider, IInvokeProvider
    {
        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface switch
            {
                PatternInterface.ScrollItem or PatternInterface.Invoke => this,
                _ => base.GetPattern(patternInterface)
            };

        public void ScrollIntoView() => ((FrameworkElement)Owner).BringIntoView();

        public void Invoke() => ((ScrollableCard)Owner).RequestInvoke();
    }
}
