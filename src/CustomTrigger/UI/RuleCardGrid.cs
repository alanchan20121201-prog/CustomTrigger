using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using CustomTrigger.Editing;
using WpfPanel = System.Windows.Controls.Panel;
using WpfSize = System.Windows.Size;

namespace CustomTrigger.UI;

public sealed class RuleCardGrid : WpfPanel
{
    public static readonly DependencyProperty ColumnsProperty =
        DependencyProperty.Register(nameof(Columns), typeof(int), typeof(RuleCardGrid),
            new FrameworkPropertyMetadata(3,
                FrameworkPropertyMetadataOptions.AffectsMeasure |
                FrameworkPropertyMetadataOptions.AffectsArrange,
                null, CoerceColumns));

    public static readonly DependencyProperty HorizontalGapProperty =
        DependencyProperty.Register(nameof(HorizontalGap), typeof(double), typeof(RuleCardGrid),
            new FrameworkPropertyMetadata(18d,
                FrameworkPropertyMetadataOptions.AffectsMeasure |
                FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty VerticalGapProperty =
        DependencyProperty.Register(nameof(VerticalGap), typeof(double), typeof(RuleCardGrid),
            new FrameworkPropertyMetadata(18d,
                FrameworkPropertyMetadataOptions.AffectsMeasure |
                FrameworkPropertyMetadataOptions.AffectsArrange));

    public int Columns
    {
        get => (int)GetValue(ColumnsProperty);
        set => SetValue(ColumnsProperty, value);
    }

    public double HorizontalGap
    {
        get => (double)GetValue(HorizontalGapProperty);
        set => SetValue(HorizontalGapProperty, value);
    }

    public double VerticalGap
    {
        get => (double)GetValue(VerticalGapProperty);
        set => SetValue(VerticalGapProperty, value);
    }

    protected override AutomationPeer OnCreateAutomationPeer() =>
        new RuleCardGridAutomationPeer(this);

    protected override WpfSize MeasureOverride(WpfSize availableSize)
    {
        if (InternalChildren.Count == 0)
        {
            return new WpfSize(0, 0);
        }
        int columns = Math.Min(Columns, InternalChildren.Count);
        double totalWidth = double.IsInfinity(availableSize.Width)
            ? M15DesignSystem.RuleContentMaxWidth
            : availableSize.Width;
        double cardWidth = Math.Max(0,
            (totalWidth - (HorizontalGap * (columns - 1))) / columns);
        double y = 0;
        int index = 0;
        while (index < InternalChildren.Count)
        {
            double rowHeight = 0;
            for (int column = 0; column < columns && index < InternalChildren.Count;
                 column++, index++)
            {
                UIElement child = InternalChildren[index];
                child.Measure(new WpfSize(cardWidth, double.PositiveInfinity));
                rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
            }
            y += rowHeight;
            if (index < InternalChildren.Count)
            {
                y += VerticalGap;
            }
        }
        return new WpfSize(totalWidth, y);
    }

    protected override WpfSize ArrangeOverride(WpfSize finalSize)
    {
        if (InternalChildren.Count == 0)
        {
            return finalSize;
        }
        int columns = Math.Min(Columns, InternalChildren.Count);
        double cardWidth = Math.Max(0,
            (finalSize.Width - (HorizontalGap * (columns - 1))) / columns);
        double[] rowHeights = new double[(InternalChildren.Count + columns - 1) / columns];
        for (int index = 0; index < InternalChildren.Count; index++)
        {
            int row = index / columns;
            rowHeights[row] = Math.Max(rowHeights[row], InternalChildren[index].DesiredSize.Height);
        }

        double y = 0;
        for (int row = 0; row < rowHeights.Length; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                int index = (row * columns) + column;
                if (index >= InternalChildren.Count)
                {
                    break;
                }
                double x = column * (cardWidth + HorizontalGap);
                InternalChildren[index].Arrange(new Rect(x, y, cardWidth, rowHeights[row]));
            }
            y += rowHeights[row] + VerticalGap;
        }
        return finalSize;
    }

    private static object CoerceColumns(DependencyObject dependencyObject, object value) =>
        Math.Max(1, (int)value);

    private sealed class RuleCardGridAutomationPeer(RuleCardGrid owner)
        : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() =>
            AutomationControlType.List;

        protected override string GetClassNameCore() => nameof(RuleCardGrid);

        protected override bool IsControlElementCore() => true;

        protected override bool IsContentElementCore() => true;

        protected override List<AutomationPeer> GetChildrenCore()
        {
            List<AutomationPeer> peers = [];
            foreach (UIElement child in owner.InternalChildren)
            {
                AutomationPeer? peer = UIElementAutomationPeer.CreatePeerForElement(child);
                if (peer is not null)
                {
                    peers.Add(peer);
                }
            }
            return peers;
        }
    }
}
