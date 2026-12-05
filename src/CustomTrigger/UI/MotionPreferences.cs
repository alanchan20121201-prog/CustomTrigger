using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace CustomTrigger.UI;

public sealed record MotionTimings(
    TimeSpan Hover,
    TimeSpan Press,
    TimeSpan Release,
    TimeSpan ChipOpen,
    TimeSpan ChipClose,
    TimeSpan PanelOpen,
    TimeSpan PanelClose,
    TimeSpan ToastIn,
    TimeSpan ToastOut,
    TimeSpan StatusChange)
{
    public static MotionTimings Standard { get; } = new(
        TimeSpan.FromMilliseconds(120),
        TimeSpan.FromMilliseconds(80),
        TimeSpan.FromMilliseconds(120),
        TimeSpan.FromMilliseconds(140),
        TimeSpan.FromMilliseconds(120),
        TimeSpan.FromMilliseconds(180),
        TimeSpan.FromMilliseconds(120),
        TimeSpan.FromMilliseconds(160),
        TimeSpan.FromMilliseconds(120),
        TimeSpan.FromMilliseconds(160));

    public static MotionTimings None { get; } = new(
        TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero,
        TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero);
}

public static class MotionPreferences
{
    public static TimeSpan ToastDuration => TimeSpan.FromMilliseconds(2600);

    public static bool Reduced =>
        !SystemParameters.ClientAreaAnimation ||
        string.Equals(Environment.GetEnvironmentVariable("CUSTOMTRIGGER_REDUCE_MOTION"),
            "1", StringComparison.Ordinal);

    public static MotionTimings Timings => Reduced ? MotionTimings.None : MotionTimings.Standard;

    public static void AnimateDouble(IAnimatable target, DependencyProperty property,
        double from, double to, TimeSpan duration)
    {
        target.BeginAnimation(property, null);
        if (duration <= TimeSpan.Zero)
        {
            target.BeginAnimation(property,
                new DoubleAnimation(to, to, new Duration(TimeSpan.Zero))
                {
                    FillBehavior = FillBehavior.HoldEnd
                });
            return;
        }
        target.BeginAnimation(property, new DoubleAnimation(from, to, new Duration(duration))
        {
            EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.HoldEnd
        });
    }

    public static void AnimateOpacity(UIElement element, double from, double to,
        TimeSpan duration) =>
        AnimateDouble(element, UIElement.OpacityProperty, from, to, duration);

    public static void AnimateTranslate(FrameworkElement element, double to, TimeSpan duration)
    {
        if (element.RenderTransform is not TranslateTransform translate)
        {
            translate = new TranslateTransform();
            element.RenderTransform = translate;
        }
        double from = duration <= TimeSpan.Zero ? 0 : translate.Y;
        if (duration <= TimeSpan.Zero)
        {
            translate.BeginAnimation(TranslateTransform.YProperty, null);
            translate.Y = 0;
            return;
        }
        AnimateDouble(translate, TranslateTransform.YProperty, from, to, duration);
    }
}
