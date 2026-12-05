using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CustomTrigger.UI;

/// <summary>
/// A realized, focusable list-item card. The production peer exposes the
/// standard Invoke and ScrollItem patterns and reports a list-item control
/// type, matching the non-virtualized card collections used by the app.
/// </summary>
public sealed class ScrollableCard : ContentControl
{
    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius),
            typeof(ScrollableCard), new FrameworkPropertyMetadata(
                new CornerRadius(0), FrameworkPropertyMetadataOptions.AffectsRender));

    static ScrollableCard()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(ScrollableCard),
            new FrameworkPropertyMetadata(typeof(ScrollableCard)));
    }

    public ScrollableCard()
    {
        Focusable = true;
        IsTabStop = true;
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public UIElement? Child
    {
        get => Content as UIElement;
        set => Content = value;
    }

    public event EventHandler? FocusRequested;
    public event EventHandler? InvokeRequested;

    internal bool RequestFocus()
    {
        FocusRequested?.Invoke(this, EventArgs.Empty);
        if (Focus())
        {
            return true;
        }
        Keyboard.Focus(this);
        return IsKeyboardFocusWithin;
    }

    internal void RequestInvoke() => InvokeRequested?.Invoke(this, EventArgs.Empty);

    protected override AutomationPeer OnCreateAutomationPeer() =>
        new ScrollableCardAutomationPeer(this);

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

        protected override AutomationControlType GetAutomationControlTypeCore() =>
            AutomationControlType.ListItem;

        protected override string GetClassNameCore() => nameof(ScrollableCard);

        protected override string GetAutomationIdCore() =>
            AutomationProperties.GetAutomationId((DependencyObject)Owner);

        protected override string GetNameCore()
        {
            string name = AutomationProperties.GetName((DependencyObject)Owner);
            return string.IsNullOrWhiteSpace(name) ? base.GetNameCore() : name;
        }

        protected override bool IsControlElementCore() => true;

        protected override bool IsContentElementCore() => true;

        protected override bool IsKeyboardFocusableCore() =>
            ((ScrollableCard)Owner).Focusable &&
            ((ScrollableCard)Owner).IsEnabled;

        protected override bool HasKeyboardFocusCore() =>
            ((ScrollableCard)Owner).IsKeyboardFocusWithin;

        protected override Rect GetBoundingRectangleCore()
        {
            Rect bounds = base.GetBoundingRectangleCore();
            if (!bounds.IsEmpty && double.IsFinite(bounds.X) &&
                double.IsFinite(bounds.Y) && double.IsFinite(bounds.Width) &&
                double.IsFinite(bounds.Height))
            {
                return bounds;
            }

            ScrollableCard ownerCard = (ScrollableCard)Owner;
            if (ownerCard.ActualWidth <= 0 || ownerCard.ActualHeight <= 0)
            {
                return new Rect(0, 0, Math.Max(0, ownerCard.ActualWidth),
                    Math.Max(0, ownerCard.ActualHeight));
            }

            DependencyObject root = ownerCard;
            DependencyObject? parent;
            while ((parent = VisualTreeHelper.GetParent(root)) is not null)
            {
                root = parent;
            }
            if (root is UIElement rootElement)
            {
                Point origin = ownerCard.TranslatePoint(new Point(0, 0), rootElement);
                return new Rect(origin, new System.Windows.Size(ownerCard.ActualWidth,
                    ownerCard.ActualHeight));
            }
            return new Rect(0, 0, ownerCard.ActualWidth, ownerCard.ActualHeight);
        }

        protected override void SetFocusCore() => ((ScrollableCard)Owner).RequestFocus();
    }
}
