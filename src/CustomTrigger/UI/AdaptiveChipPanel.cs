using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using CustomTrigger.Editing;

namespace CustomTrigger.UI;

/// <summary>
/// Lays out a fixed single-line title followed by width-measured chips.
/// The first line holds any number of chips that fit in 638 DIP. A second
/// line is used only when the measured chip total exceeds that capacity.
/// </summary>
public sealed class AdaptiveChipPanel : System.Windows.Controls.Panel
{
    private const double RowHeight = M15DesignSystem.BlockRowHeight;
    private const double TwoRowHeight = M15DesignSystem.BlockRowMaxHeight;
    private const double HitTargetHeight = M15DesignSystem.MinimumHitTarget;
    private const double TitleChipGap = 10;
    private const double ChipGap = 4;

    private Border? _overflowIndicator;
    private TextBlock? _overflowLabel;
    private int _overflowCount;

    public int OverflowCount => _overflowCount;
    public string OverflowText => _overflowLabel?.Text ?? "";
    private UIElement? TitleElement => InternalChildren.Cast<UIElement>()
        .FirstOrDefault(child => !ReferenceEquals(child, _overflowIndicator));

    public void EnableOverflowIndicator()
    {
        if (_overflowIndicator is not null)
        {
            return;
        }

        _overflowLabel = new TextBlock
        {
            Text = "+0",
            FontSize = 12,
            Foreground = TryBrush("TextSecondaryBrush", Brushes.DimGray),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap
        };
        _overflowIndicator = new Border
        {
            Tag = "BlockChipOverflow",
            Height = HitTargetHeight,
            MinWidth = M15DesignSystem.MinimumHitTarget,
            MaxWidth = M15DesignSystem.ChipMaxWidth,
            Padding = new Thickness(0),
            Margin = new Thickness(0),
            Background = Brushes.Transparent,
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new Border
            {
                Height = M15DesignSystem.ChipHeight,
                Padding = new Thickness(6, 0, 6, 0),
                CornerRadius = new CornerRadius(6),
                Background = TryBrush("SurfaceSunkenBrush", Brushes.WhiteSmoke),
                BorderBrush = TryBrush("BorderSoftBrush", Brushes.LightGray),
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = _overflowLabel
            }
        };
        AutomationProperties.SetName(_overflowIndicator, "More parameters");
        Children.Add(_overflowIndicator);
        InvalidateMeasure();
    }

    protected override System.Windows.Size MeasureOverride(System.Windows.Size availableSize)
    {
        if (InternalChildren.Count == 0)
        {
            return new System.Windows.Size(0, RowHeight);
        }

        double width = double.IsInfinity(availableSize.Width)
            ? M15DesignSystem.ChipLineCapacity + M15DesignSystem.ChipMaxWidth
            : Math.Max(1, availableSize.Width);
        UIElement? title = TitleElement;
        if (title is null)
        {
            return new System.Windows.Size(width, RowHeight);
        }
        title.Measure(new System.Windows.Size(width, RowHeight));

        foreach ((UIElement chip, _) in OrdinaryChips())
        {
            chip.Measure(new System.Windows.Size(M15DesignSystem.ChipMaxWidth, RowHeight));
        }
        _overflowIndicator?.Measure(new System.Windows.Size(
            M15DesignSystem.ChipMaxWidth, RowHeight));

        PanelLayout layout = BuildLayout(width);
        return new System.Windows.Size(width,
            layout.SecondLine ? TwoRowHeight : RowHeight);
    }

    protected override System.Windows.Size ArrangeOverride(System.Windows.Size finalSize)
    {
        if (InternalChildren.Count == 0)
        {
            return finalSize;
        }

        double width = Math.Max(1, finalSize.Width);
        UIElement? title = TitleElement;
        if (title is not null)
        {
            double titleWidth = Math.Min(title.DesiredSize.Width, width);
            title.Arrange(new Rect(0, 0, titleWidth, RowHeight));
        }
        foreach (PanelPlacement placement in BuildLayout(width).Placements)
        {
            placement.Element.Arrange(placement.Bounds);
        }
        return finalSize;
    }

    private PanelLayout BuildLayout(double width)
    {
        UIElement? title = TitleElement;
        double titleWidth = title is null
            ? 0
            : Math.Min(title.DesiredSize.Width, width);
        double firstStart = titleWidth + TitleChipGap;
        double firstCapacity = Math.Min(M15DesignSystem.ChipLineCapacity,
            Math.Max(0, width - firstStart));
        double secondCapacity = Math.Min(M15DesignSystem.ChipLineCapacity, width);

        List<(UIElement Chip, double Width)> ordinary = OrdinaryChips().ToList();
        HashSet<UIElement> visible = [];
        List<(UIElement Chip, double Width, bool Second)> placements = [];
        double firstWidth = 0;
        double secondWidth = 0;
        int firstCount = 0;
        int secondCount = 0;

        foreach ((UIElement chip, double chipWidth) in ordinary)
        {
            double firstAdvance = firstCount == 0 ? chipWidth : ChipGap + chipWidth;
            if (firstWidth + firstAdvance <= firstCapacity)
            {
                firstWidth += firstAdvance;
                firstCount++;
                visible.Add(chip);
                placements.Add((chip, chipWidth, false));
                continue;
            }

            double secondAdvance = secondCount == 0 ? chipWidth : ChipGap + chipWidth;
            if (secondWidth + secondAdvance <= secondCapacity)
            {
                secondWidth += secondAdvance;
                secondCount++;
                visible.Add(chip);
                placements.Add((chip, chipWidth, true));
            }
        }

        int hiddenCount = ordinary.Count - visible.Count;
        if (_overflowIndicator is not null)
        {
            _overflowIndicator.Measure(new System.Windows.Size(
                M15DesignSystem.ChipMaxWidth, RowHeight));
            double overflowWidth = EffectiveWidth(_overflowIndicator);
            while (hiddenCount > 0)
            {
                double advance = secondCount == 0
                    ? overflowWidth
                    : ChipGap + overflowWidth;
                if (secondWidth + advance <= secondCapacity)
                {
                    break;
                }

                int removableIndex = placements.FindLastIndex(candidate => candidate.Second);
                if (removableIndex < 0)
                {
                    break;
                }
                (UIElement Chip, double Width, bool Second) removable = placements[removableIndex];
                placements.RemoveAt(removableIndex);
                visible.Remove(removable.Chip);
                secondWidth -= secondCount == 1
                    ? removable.Width
                    : ChipGap + removable.Width;
                secondCount--;
                hiddenCount++;
            }
        }

        List<PanelPlacement> arranged = [];
        double x = firstStart;
        int placedFirst = 0;
        foreach ((UIElement chip, double chipWidth, bool second) in placements)
        {
            if (second)
            {
                continue;
            }
            if (placedFirst > 0)
            {
                x += ChipGap;
            }
            arranged.Add(new PanelPlacement(chip, new Rect(
                x, VerticalOffset(chip, false), chipWidth, chip.DesiredSize.Height)));
            x += chipWidth;
            placedFirst++;
        }

        x = 0;
        int placedSecond = 0;
        foreach ((UIElement chip, double chipWidth, bool second) in placements)
        {
            if (!second)
            {
                continue;
            }
            if (placedSecond > 0)
            {
                x += ChipGap;
            }
            arranged.Add(new PanelPlacement(chip, new Rect(
                x, VerticalOffset(chip, true), chipWidth, chip.DesiredSize.Height)));
            x += chipWidth;
            placedSecond++;
        }

        bool overflowVisible = hiddenCount > 0;
        if (_overflowIndicator is not null)
        {
            if (overflowVisible)
            {
                double overflowWidth = EffectiveWidth(_overflowIndicator);
                if (placedSecond > 0)
                {
                    x += ChipGap;
                }
                double available = Math.Max(0, secondCapacity - x);
                overflowWidth = Math.Min(overflowWidth, available > 0
                    ? available
                    : secondCapacity);
                arranged.Add(new PanelPlacement(_overflowIndicator, new Rect(
                    x, VerticalOffset(_overflowIndicator, true),
                    overflowWidth, _overflowIndicator.DesiredSize.Height)));
                _overflowLabel!.Text = $"+{hiddenCount}";
                _overflowIndicator.Visibility = Visibility.Visible;
                AutomationProperties.SetName(_overflowIndicator,
                    $"More parameters, {hiddenCount} hidden");
            }
            else
            {
                _overflowIndicator.Visibility = Visibility.Hidden;
                arranged.Add(new PanelPlacement(_overflowIndicator, new Rect(0, 0, 0, 0)));
            }
        }
        _overflowCount = hiddenCount;

        foreach ((UIElement chip, _) in ordinary)
        {
            if (!visible.Contains(chip))
            {
                chip.Visibility = Visibility.Hidden;
                arranged.Add(new PanelPlacement(chip, new Rect(0, 0, 0, 0)));
            }
            else
            {
                chip.Visibility = Visibility.Visible;
            }
        }

        return new PanelLayout(arranged,
            placedSecond > 0 || overflowVisible, hiddenCount);
    }

    private IEnumerable<(UIElement Chip, double Width)> OrdinaryChips()
    {
        UIElement? title = TitleElement;
        foreach (UIElement chip in InternalChildren.Cast<UIElement>())
        {
            if (ReferenceEquals(chip, title) ||
                ReferenceEquals(chip, _overflowIndicator))
            {
                continue;
            }
            yield return (chip, EffectiveWidth(chip));
        }
    }

    private static double VerticalOffset(UIElement chip, bool secondLine)
    {
        double lineTop = secondLine ? HitTargetHeight : (RowHeight - HitTargetHeight) / 2;
        return lineTop + Math.Max(0,
            (HitTargetHeight - chip.DesiredSize.Height) / 2);
    }

    private static double EffectiveWidth(UIElement chip) => Math.Min(
        M15DesignSystem.ChipMaxWidth, Math.Max(0, chip.DesiredSize.Width));

    private static Brush TryBrush(string resourceKey, Brush fallback) =>
        Application.Current?.TryFindResource(resourceKey) as Brush ?? fallback;

    private sealed record PanelPlacement(UIElement Element, Rect Bounds);
    private sealed record PanelLayout(
        IReadOnlyList<PanelPlacement> Placements,
        bool SecondLine,
        int HiddenCount);
}
