using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CustomTrigger.UI;

public static class MotionBehavior
{
    private static readonly DependencyProperty IsHookedProperty =
        DependencyProperty.RegisterAttached("IsHooked", typeof(bool),
            typeof(MotionBehavior), new PropertyMetadata(false));

    public static readonly DependencyProperty ButtonPressEnabledProperty =
        DependencyProperty.RegisterAttached("ButtonPressEnabled", typeof(bool),
            typeof(MotionBehavior), new PropertyMetadata(false, OnButtonPressEnabledChanged));

    public static void SetButtonPressEnabled(DependencyObject element, bool value) =>
        element.SetValue(ButtonPressEnabledProperty, value);

    public static bool GetButtonPressEnabled(DependencyObject element) =>
        (bool)element.GetValue(ButtonPressEnabledProperty);

    public static void AnimateCardLift(FrameworkElement card, bool hovered)
    {
        TimeSpan duration = MotionPreferences.Timings.Hover;
        MotionPreferences.AnimateTranslate(card,
            MotionPreferences.Reduced ? 0 : hovered ? -1 : 0, duration);
    }

    private static void OnButtonPressEnabledChanged(DependencyObject dependencyObject,
        DependencyPropertyChangedEventArgs args)
    {
        if (dependencyObject is not Button button || args.NewValue is not true ||
            (bool)button.GetValue(IsHookedProperty))
        {
            return;
        }
        button.SetValue(IsHookedProperty, true);
        if (button.RenderTransform is not TranslateTransform)
        {
            button.RenderTransform = new TranslateTransform();
        }
        button.PreviewMouseLeftButtonDown += (_, _) =>
            MotionPreferences.AnimateTranslate(button, 1,
                MotionPreferences.Reduced ? TimeSpan.Zero : MotionPreferences.Timings.Press);
        button.PreviewMouseLeftButtonUp += (_, _) =>
            MotionPreferences.AnimateTranslate(button, 0,
                MotionPreferences.Reduced ? TimeSpan.Zero : MotionPreferences.Timings.Release);
        button.LostMouseCapture += (_, _) =>
            MotionPreferences.AnimateTranslate(button, 0,
                MotionPreferences.Reduced ? TimeSpan.Zero : MotionPreferences.Timings.Release);
        button.MouseLeave += (_, _) =>
        {
            if (Mouse.LeftButton != MouseButtonState.Pressed)
            {
                MotionPreferences.AnimateTranslate(button, 0,
                    MotionPreferences.Reduced ? TimeSpan.Zero : MotionPreferences.Timings.Release);
            }
        };
    }
}
