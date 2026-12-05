using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CustomTrigger.Models;
using CustomTrigger.Services;
using CustomTrigger.UI;
using WpfApplication = System.Windows.Application;
using WpfColor = System.Windows.Media.Color;
using WpfRect = System.Windows.Rect;

namespace CustomTrigger.Tests;

internal static partial class Program
{
    private static readonly WpfColor Rc13Primary = WpfColor.FromRgb(0x25, 0x63, 0xEB);
    private static readonly WpfColor Rc13Action = WpfColor.FromRgb(0x2A, 0x91, 0x5E);

    private static Task TestRc13SelectedFrameAndStripeAsync()
    {
        using TestArea area = new("rc13-selected-frame");
        Rule rule = CaptureFixture.Rules()[0].Clone();
        rule.Blocks =
        [
            Block("rc13_selected", RuleTypes.OpenFolder),
            Block("rc13_unselected", RuleTypes.Notify)
        ];
        using AppController controller = CreateRc4Controller(area, [rule]);

        RunOnSta(() =>
        {
            EnsureTestApplication();
            RuleEditorWindow editor = new(controller, rule.Clone());
            editor.PrepareCaptureState("rc13_selected", openTriggerParameters: false);
            FrameworkElement root = (FrameworkElement)editor.Content;
            LayoutAt(root, 900, 600);
            DrainDispatcher(editor.Dispatcher);
            LayoutAt(root, 900, 600);

            ScrollableCard card = Card(root, "rc13_selected");
            ScrollableCard unselected = Card(root, "rc13_unselected");
            BlockSelectionOutline frame = VisualDescendants<BlockSelectionOutline>(card)
                .Single(candidate => Equals(candidate.Tag, "BlockCardOutline"));
            Border stripe = VisualDescendants<Border>(card)
                .Single(candidate => Equals(candidate.Tag, "BlockCategoryStripe"));
            BlockSelectionOutline unselectedFrame =
                VisualDescendants<BlockSelectionOutline>(unselected)
                .Single(candidate => Equals(candidate.Tag, "BlockCardOutline"));

            Equal(2d, frame.StrokeThickness);
            Equal(10d, frame.Radius);
            Equal(true, Equals(frame.Stroke,
                WpfApplication.Current.FindResource("PrimaryBrush")));
            Equal(1d, unselectedFrame.StrokeThickness);

            WpfRect frameBounds = BoundsIn(frame, root);
            WpfRect cardBounds = BoundsIn(card, root);
            WpfRect stripeBounds = BoundsIn(stripe, root);
            Equal(cardBounds, frameBounds);
            Equal(4d, stripe.ActualWidth);
            double stroke = frame.StrokeThickness;
            WpfRect paintedFrame = new(frameBounds.Left - stroke,
                frameBounds.Top - stroke, frameBounds.Width + (stroke * 2),
                frameBounds.Height + (stroke * 2));
            True(stripeBounds.Left >= paintedFrame.Left + stroke,
                $"The category stripe {stripeBounds} must remain outside frame stroke " +
                $"{paintedFrame}.");

            int width = (int)Math.Ceiling(root.ActualWidth);
            int height = (int)Math.Ceiling(root.ActualHeight);
            RenderTargetBitmap bitmap = new(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(root);
            int stride = width * 4;
            byte[] pixels = new byte[stride * height];
            bitmap.CopyPixels(pixels, stride, 0);

            double inset = frame.Radius + 2;
            List<PixelSample> top = SamplePrimary(pixels, stride, width, height,
                new WpfRect(paintedFrame.Left + inset, paintedFrame.Top,
                    Math.Max(1, paintedFrame.Width - (inset * 2)), stroke),
                "top");
            List<PixelSample> right = SamplePrimary(pixels, stride, width, height,
                new WpfRect(paintedFrame.Right - stroke,
                    paintedFrame.Top + inset, stroke,
                    Math.Max(1, paintedFrame.Height - (inset * 2))),
                "right");
            List<PixelSample> bottom = SamplePrimary(pixels, stride, width, height,
                new WpfRect(paintedFrame.Left + inset, paintedFrame.Bottom - stroke,
                    Math.Max(1, paintedFrame.Width - (inset * 2)), stroke),
                "bottom");
            List<PixelSample> left = SamplePrimary(pixels, stride, width, height,
                new WpfRect(paintedFrame.Left, paintedFrame.Top + inset,
                    stroke, Math.Max(1, paintedFrame.Height - (inset * 2))),
                "left");

            WpfRect stripeCenter = new(stripeBounds.Left + 1,
                stripeBounds.Top + 12, Math.Max(1, stripeBounds.Width - 1),
                Math.Max(1, stripeBounds.Height - 24));
            PixelSample? stripePrimary = FindPrimary(pixels, stride, width, height,
                stripeCenter);
            True(stripePrimary is null,
                $"Primary selection pixels must not cover the independent category " +
                $"stripe; card={cardBounds}, frame={paintedFrame}, stripe={stripeBounds}, " +
                $"sample-region={stripeCenter}, first-primary={stripePrimary}.");
            PixelSample stripeSample = SampleAt(pixels, stride, width, height,
                stripeBounds.Left + (stripeBounds.Width / 2),
                stripeBounds.Top + (stripeBounds.Height / 2));
            True(ColorsClose(stripeSample.Color, Rc13Action, tolerance: 3),
                $"The category stripe must remain visibly green at its center; " +
                $"sampled {stripeSample}.");

            Console.WriteLine(
                $"      selected frame: top={top[0]} right={right[0]} " +
                $"bottom={bottom[0]} left={left[0]}; stripe={stripeSample}");
            editor.Close();
        });
        return Task.CompletedTask;
    }

    private static List<PixelSample> SamplePrimary(byte[] pixels, int stride,
        int width, int height, WpfRect bounds, string edge)
    {
        List<PixelSample> samples = [];
        int left = Math.Max(0, (int)Math.Floor(bounds.Left));
        int top = Math.Max(0, (int)Math.Floor(bounds.Top));
        int right = Math.Min(width, (int)Math.Ceiling(bounds.Right));
        int bottom = Math.Min(height, (int)Math.Ceiling(bounds.Bottom));
        for (int y = top; y < bottom; y++)
        {
            for (int x = left; x < right; x++)
            {
                PixelSample sample = PixelAt(pixels, stride, x, y);
                if (ColorsClose(sample.Color, Rc13Primary, tolerance: 3))
                {
                    samples.Add(sample);
                }
            }
        }
        True(samples.Count > 0,
            $"The rendered selection frame has no Primary pixels on its {edge} edge.");
        return samples;
    }

    private static PixelSample? FindPrimary(byte[] pixels, int stride, int width,
        int height, WpfRect bounds)
    {
        int left = Math.Max(0, (int)Math.Floor(bounds.Left));
        int top = Math.Max(0, (int)Math.Floor(bounds.Top));
        int right = Math.Min(width, (int)Math.Ceiling(bounds.Right));
        int bottom = Math.Min(height, (int)Math.Ceiling(bounds.Bottom));
        for (int y = top; y < bottom; y++)
        {
            for (int x = left; x < right; x++)
            {
                if (ColorsClose(PixelAt(pixels, stride, x, y).Color,
                        Rc13Primary, tolerance: 3))
                {
                    return PixelAt(pixels, stride, x, y);
                }
            }
        }
        return null;
    }

    private static PixelSample SampleAt(byte[] pixels, int stride, int width,
        int height, double x, double y)
    {
        int sampleX = Math.Clamp((int)Math.Floor(x), 0, width - 1);
        int sampleY = Math.Clamp((int)Math.Floor(y), 0, height - 1);
        return PixelAt(pixels, stride, sampleX, sampleY);
    }

    private static PixelSample PixelAt(byte[] pixels, int stride, int x, int y)
    {
        int offset = (y * stride) + (x * 4);
        return new PixelSample(x, y,
            WpfColor.FromRgb(pixels[offset + 2], pixels[offset + 1], pixels[offset]));
    }

    private static bool ColorsClose(WpfColor actual, WpfColor expected, int tolerance) =>
        Math.Abs(actual.R - expected.R) <= tolerance &&
        Math.Abs(actual.G - expected.G) <= tolerance &&
        Math.Abs(actual.B - expected.B) <= tolerance;

    private sealed record PixelSample(int X, int Y, WpfColor Color)
    {
        public override string ToString() =>
            $"({X},{Y}) #{Color.R:X2}{Color.G:X2}{Color.B:X2}";
    }
}
