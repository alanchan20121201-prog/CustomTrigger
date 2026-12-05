using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace CustomTrigger.UI;

public sealed class DropTargetMarker : Border
{
    protected override AutomationPeer OnCreateAutomationPeer() =>
        new DropTargetMarkerAutomationPeer(this);

    private sealed class DropTargetMarkerAutomationPeer(DropTargetMarker owner)
        : FrameworkElementAutomationPeer(owner)
    {
        protected override bool IsControlElementCore() => true;

        protected override bool IsContentElementCore() => true;

        protected override AutomationControlType GetAutomationControlTypeCore() =>
            AutomationControlType.Group;
    }
}
