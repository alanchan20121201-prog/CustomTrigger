using System.Windows;
using System.Windows.Media;
using WpfPen = System.Windows.Media.Pen;
using WpfSize = System.Windows.Size;

namespace CustomTrigger.UI;

/// <summary>
/// Draws card chrome without taking layout space. Selected strokes sit outside
/// the content grid so the independent category stripe remains visible.
/// </summary>
public sealed class BlockSelectionOutline : FrameworkElement
{
    public static readonly DependencyProperty StrokeProperty =
        DependencyProperty.Register(nameof(Stroke), typeof(Brush),
            typeof(BlockSelectionOutline), new FrameworkPropertyMetadata(
                null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeThicknessProperty =
        DependencyProperty.Register(nameof(StrokeThickness), typeof(double),
            typeof(BlockSelectionOutline), new FrameworkPropertyMetadata(
                1d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty RadiusProperty =
        DependencyProperty.Register(nameof(Radius), typeof(double),
            typeof(BlockSelectionOutline), new FrameworkPropertyMetadata(
                10d, FrameworkPropertyMetadataOptions.AffectsRender));

    public BlockSelectionOutline()
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = false;
    }

    public Brush? Stroke
    {
        get => (Brush?)GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public double StrokeThickness
    {
        get => (double)GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    public double Radius
    {
        get => (double)GetValue(RadiusProperty);
        set => SetValue(RadiusProperty, value);
    }

    protected override WpfSize MeasureOverride(WpfSize availableSize) => default;

    protected override WpfSize ArrangeOverride(WpfSize finalSize) => finalSize;

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        if (Stroke is null || StrokeThickness <= 0 || ActualWidth <= 0 ||
            ActualHeight <= 0)
        {
            return;
        }

        bool outside = StrokeThickness >= 2;
        double centerInset = outside ? -1 : 0.5;
        Rect stroke = new(centerInset, centerInset,
            ActualWidth - (centerInset * 2),
            ActualHeight - (centerInset * 2));
        drawingContext.DrawRoundedRectangle(null,
            new WpfPen(Stroke, StrokeThickness), stroke, Radius, Radius);
    }
}
