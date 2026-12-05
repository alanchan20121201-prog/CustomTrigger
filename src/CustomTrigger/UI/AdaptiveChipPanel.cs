using System.Windows;
using System.Windows.Controls;
using CustomTrigger.Editing;

namespace CustomTrigger.UI;

/// <summary>
/// Lays out a fixed single-line title followed by chips. Chips stay beside the
/// title when they fit and otherwise continue on one indented second row.
/// </summary>
public sealed class AdaptiveChipPanel : System.Windows.Controls.Panel
{
    private const double RowHeight = M15DesignSystem.BlockRowHeight;
    private const double TwoRowHeight = M15DesignSystem.BlockRowMaxHeight;
    private const double HitTargetHeight = M15DesignSystem.MinimumHitTarget;
    private const double TitleChipGap = 8;

    protected override System.Windows.Size MeasureOverride(System.Windows.Size availableSize)
    {
        if (InternalChildren.Count == 0)
        {
            return new System.Windows.Size(0, RowHeight);
        }

        double width = double.IsInfinity(availableSize.Width)
            ? 800
            : Math.Max(1, availableSize.Width);
        UIElement title = InternalChildren[0];
        title.Measure(new System.Windows.Size(width, RowHeight));
        double titleWidth = Math.Min(title.DesiredSize.Width, width);

        double firstLineX = titleWidth + TitleChipGap;
        double secondLineX = 0;
        bool secondLine = false;
        int firstLineChips = 0;
        int visibleChips = 0;
        for (int index = 1; index < InternalChildren.Count; index++)
        {
            UIElement chip = InternalChildren[index];
            chip.Measure(new System.Windows.Size(M15DesignSystem.ChipMaxWidth, RowHeight));
            double chipWidth = Math.Min(M15DesignSystem.ChipMaxWidth, chip.DesiredSize.Width);
            if (!secondLine && firstLineChips >= 2)
            {
                secondLine = true;
            }
            double x = secondLine ? secondLineX : firstLineX;
            if (x + chipWidth <= width)
            {
                if (!secondLine)
                {
                    firstLineX = x + chipWidth + 4;
                    firstLineChips++;
                }
                else
                {
                    secondLineX = x + chipWidth + 4;
                }
                chip.Visibility = Visibility.Visible;
                visibleChips++;
                continue;
            }

            if (!secondLine && chipWidth <= width)
            {
                secondLine = true;
                secondLineX = chipWidth + 4;
                chip.Visibility = Visibility.Visible;
                visibleChips++;
                continue;
            }

            chip.Visibility = Visibility.Collapsed;
        }

        // An explicit +N chip is supplied by the caller; collapse ordinary chips
        // only after both rows are full, preserving the fixed 40/64 contract.
        if (visibleChips == 0 && InternalChildren.Count > 1)
        {
            InternalChildren[1].Visibility = Visibility.Visible;
        }

        return new System.Windows.Size(width,
            secondLine ? TwoRowHeight : RowHeight);
    }

    protected override System.Windows.Size ArrangeOverride(System.Windows.Size finalSize)
    {
        if (InternalChildren.Count == 0)
        {
            return finalSize;
        }

        double width = Math.Max(1, finalSize.Width);
        UIElement title = InternalChildren[0];
        double titleWidth = Math.Min(title.DesiredSize.Width, width);
        title.Arrange(new Rect(0, 0, titleWidth, RowHeight));
        double firstLineX = titleWidth + TitleChipGap;
        double secondLineX = 0;
        bool secondLine = false;
        int firstLineChips = 0;
        foreach (UIElement chip in InternalChildren.Cast<UIElement>().Skip(1))
        {
            if (chip.Visibility != Visibility.Visible)
            {
                chip.Arrange(new Rect(0, 0, 0, 0));
                continue;
            }

            double chipWidth = Math.Min(M15DesignSystem.ChipMaxWidth,
                Math.Max(0, chip.DesiredSize.Width));
            if (!secondLine && firstLineChips >= 2)
            {
                secondLine = true;
            }
            double x = secondLine ? secondLineX : firstLineX;
            if (x + chipWidth > width && !secondLine)
            {
                secondLine = true;
                x = secondLineX;
            }
            double lineTop = secondLine ? HitTargetHeight : (RowHeight - HitTargetHeight) / 2;
            double y = lineTop +
                Math.Max(0, (HitTargetHeight - chip.DesiredSize.Height) / 2);
            chip.Arrange(new Rect(x, y, Math.Max(0, Math.Min(chipWidth, width - x)),
                Math.Min(chip.DesiredSize.Height, RowHeight)));
            if (secondLine)
            {
                secondLineX = x + chipWidth + 4;
            }
            else
            {
                firstLineX = x + chipWidth + 4;
                firstLineChips++;
            }
        }
        return finalSize;
    }
}
