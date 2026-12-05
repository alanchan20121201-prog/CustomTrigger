using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CustomTrigger.Editing;
using CustomTrigger.Models;
using CustomTrigger.UI;
using MediaColor = System.Windows.Media.Color;
using WpfButton = System.Windows.Controls.Button;
using WpfRect = System.Windows.Rect;
using WpfSize = System.Windows.Size;

namespace CustomTrigger.Tests;

internal static partial class Program
{
    private static readonly string[] Rc7CaptureNames =
    [
        "01-main",
        "02-empty",
        "03-editor-collapsed",
        "04-editor-expanded",
        "05-plus-panel",
        "06-history",
        "07-dialog",
        "08-toast"
    ];

    private static Task TestRc7InsertionMarkerLifecycleAsync()
    {
        Rule rule = CaptureFixture.Rules()[0].Clone();
        BlockDropTarget remembered = BlockDropTarget.EndOfRoot(rule.Blocks.Count);
        BlockDropTarget different = new(
            new BlockSequenceAddress(null, BlockSequenceKind.Root), 0);

        Equal(Visibility.Collapsed, RuleEditorWindow.InsertionMarkerVisibility(
            dragActive: false, remembered, remembered));
        Equal(Visibility.Visible, RuleEditorWindow.InsertionMarkerVisibility(
            dragActive: true, remembered, remembered));
        Equal(Visibility.Collapsed, RuleEditorWindow.InsertionMarkerVisibility(
            dragActive: true, remembered, different));
        Equal("Editor.Sequence.Block.drag_container.Body.0",
            RuleEditorWindow.DropTargetAutomationId(new BlockDropTarget(
                new BlockSequenceAddress("drag_container", BlockSequenceKind.Body), 0)));
        Equal("Editor.Sequence.Block.depth_5.Body.0",
            RuleEditorWindow.DropTargetAutomationId(new BlockDropTarget(
                new BlockSequenceAddress("depth_5", BlockSequenceKind.Body), 0)));
        Equal("Editor.Sequence.Block.invalid_container.Body.0",
            RuleEditorWindow.DropTargetAutomationId(new BlockDropTarget(
                new BlockSequenceAddress("invalid_container", BlockSequenceKind.Body), 0)));

        BlockEditorModel model = new(rule);
        int changedCount = 0;
        model.Changed += (_, _) => changedCount++;
        model.SetInsertionTarget(remembered);
        Equal(remembered, model.InsertionTarget);
        Equal(0, changedCount);

        using TestArea area = new("rc7-marker-state");
        using AppController controller = CreateRc4Controller(area, CaptureFixture.Rules());
        RunOnSta(() =>
        {
            EnsureTestApplication();
            RuleEditorWindow window = new(controller, rule);
            window.PrepareCaptureState(rule.Blocks[0].Id, openTriggerParameters: false);
            FrameworkElement root = (FrameworkElement)window.Content;
            root.Measure(new WpfSize(1180, 760));
            root.Arrange(new WpfRect(0, 0, 1180, 760));
            root.UpdateLayout();

            True(!window.IsPointerDragActive,
                "Normal capture state must not be a pointer drag.");
            True(!window.HasKeyboardFocus,
                "Offscreen capture state must not synthesize keyboard focus.");
            Equal(0, window.VisibleInsertionMarkerCount);

            window.PrepareCaptureState(rule.Blocks[1].Id, openTriggerParameters: false);
            root.Measure(new WpfSize(1180, 760));
            root.Arrange(new WpfRect(0, 0, 1180, 760));
            root.UpdateLayout();
            Equal(0, window.VisibleInsertionMarkerCount);

            ScrollableCard selectedCard = VisualDescendants<ScrollableCard>(root)
                .Single(card => AutomationProperties.GetAutomationId(card) ==
                                $"Block.{rule.Blocks[1].Id}");
            BlockSelectionOutline selectedOutline =
                VisualDescendants<BlockSelectionOutline>(selectedCard)
                .Single(candidate => Equals(candidate.Tag, "BlockCardOutline"));
            Equal(2d, selectedOutline.StrokeThickness);
            SolidColorBrush selectedBrush = selectedOutline.Stroke as SolidColorBrush ??
                                            throw new InvalidOperationException(
                                                "The selected frame must retain a solid brush.");
            Equal(MediaColor.FromRgb(0x25, 0x63, 0xEB), selectedBrush.Color);

            WpfButton add = VisualDescendants<WpfButton>(root)
                .Single(button => AutomationProperties.GetAutomationId(button) ==
                                  "Editor.AddBlock");
            Equal(1d, add.BorderThickness.Left);
            True(((SolidColorBrush)add.BorderBrush).Color !=
                 MediaColor.FromRgb(0x25, 0x63, 0xEB),
                "The add row border is neutral and must not be mistaken for the drag marker.");
            window.Close();
        });
        return Task.CompletedTask;
    }

    private static Task TestRc7OffscreenCaptureRegressionAsync()
    {
        IReadOnlyList<CaptureLineHit> syntheticHits = FindStrayInsertionLines(
            SyntheticCapture(withStrayLine: true));
        Equal(1, syntheticHits.Count);
        Equal(80, syntheticHits[0].Top);
        Equal(2, syntheticHits[0].Height);

        Equal(0, FindStrayInsertionLines(
            SyntheticCapture(withStrayLine: false)).Count);

        using TestArea area = new("rc7-offscreen");
        string captures = Path.Combine(area.Paths.DataDirectory, "captures");
        RunOnSta(() =>
        {
            EnsureTestApplication();
            VisualCaptureService.Capture(captures, "rc7-offscreen-test");
        });
        Equal(8, VerifyRc7CaptureDirectory(captures));
        return Task.CompletedTask;
    }

    private static int VerifyRc7CaptureDirectory(string captures)
    {
        List<CaptureLineHit> hits = [];
        foreach (string name in Rc7CaptureNames)
        {
            string png = Path.Combine(captures, name + ".png");
            string metadata = Path.Combine(captures, name + ".txt");
            True(File.Exists(png), $"Missing generated capture {name}.png.");
            True(File.Exists(metadata), $"Missing generated capture metadata {name}.txt.");
            True(File.ReadAllText(metadata).Contains(
                    "mode=offscreen-render-target-bitmap", StringComparison.Ordinal),
                $"{name} was not rendered offscreen.");
            hits.AddRange(FindStrayInsertionLines(png));
        }
        True(hits.Count == 0,
            "Stray drag-only insertion lines remain: " +
            string.Join(", ", hits.Select(hit =>
                $"{hit.Path} y={hit.Top} h={hit.Height} x={hit.Left}..{hit.Right}")));
        return Rc7CaptureNames.Length;
    }

    private static BitmapSource SyntheticCapture(bool withStrayLine)
    {
        const int width = 1180;
        const int height = 240;
        const int stride = width * 4;
        byte[] pixels = new byte[stride * height];
        FillRect(pixels, stride, 0, 0, width, height,
            new ColorBytes(0xF4, 0xF5, 0xF8));

        if (withStrayLine)
        {
            FillRect(pixels, stride, 130, 80, 918, 2,
                new ColorBytes(0x25, 0x63, 0xEB));
        }
        else
        {
            FillRect(pixels, stride, 130, 100, 918, 80,
                new ColorBytes(0xFF, 0xFF, 0xFF));
            FillRect(pixels, stride, 130, 100, 918, 2,
                new ColorBytes(0x25, 0x63, 0xEB));
            FillRect(pixels, stride, 130, 178, 918, 2,
                new ColorBytes(0x25, 0x63, 0xEB));
            FillRect(pixels, stride, 1050, 20, 106, 34,
                new ColorBytes(0x25, 0x63, 0xEB));
        }

        BitmapSource bitmap = BitmapSource.Create(width, height, 96, 96,
            PixelFormats.Bgra32, null, pixels, stride);
        bitmap.Freeze();
        return bitmap;
    }

    private static void FillRect(byte[] pixels, int stride, int left, int top,
        int width, int height, ColorBytes color)
    {
        for (int y = top; y < top + height; y++)
        {
            for (int x = left; x < left + width; x++)
            {
                int offset = (y * stride) + (x * 4);
                pixels[offset] = color.Blue;
                pixels[offset + 1] = color.Green;
                pixels[offset + 2] = color.Red;
                pixels[offset + 3] = 0xFF;
            }
        }
    }

    private static IReadOnlyList<CaptureLineHit> FindStrayInsertionLines(string path)
    {
        using FileStream stream = File.OpenRead(path);
        BitmapFrame frame = BitmapFrame.Create(stream,
            BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        IReadOnlyList<CaptureLineHit> hits = FindStrayInsertionLines(frame);
        return hits.Select(hit => hit with { Path = Path.GetFileName(path) }).ToList();
    }

    private static IReadOnlyList<CaptureLineHit> FindStrayInsertionLines(
        BitmapSource bitmap)
    {
        FormatConvertedBitmap converted = new(bitmap, PixelFormats.Bgra32, null, 0);
        int stride = (converted.PixelWidth * 32 + 7) / 8;
        byte[] pixels = new byte[stride * converted.PixelHeight];
        converted.CopyPixels(pixels, stride, 0);

        int minimumRun = Math.Max(600, converted.PixelWidth * 55 / 100);
        List<HorizontalBand> bands = [];
        for (int y = 1; y < converted.PixelHeight - 2; y++)
        {
            foreach ((int left, int right) in PrimaryRuns(
                         pixels, stride, converted.PixelWidth, y, minimumRun))
            {
                HorizontalBand? prior = bands.LastOrDefault(band =>
                    band.Bottom == y - 1 &&
                    Math.Abs(band.Left - left) <= 16 &&
                    Math.Abs(band.Right - right) <= 16);
                if (prior is null)
                {
                    bands.Add(new HorizontalBand(left, right, y, y));
                }
                else
                {
                    prior.Bottom = y;
                }
            }
        }

        List<CaptureLineHit> hits = [];
        foreach (HorizontalBand band in bands)
        {
            int height = band.Bottom - band.Top + 1;
            if (height is < 2 or > 4 ||
                IsCompleteSelectionFrame(bands, pixels, stride,
                    converted.PixelWidth, converted.PixelHeight, band) ||
                !HasMatchingBackgroundOnBothSides(
                    pixels, stride, converted.PixelWidth, converted.PixelHeight, band))
            {
                continue;
            }
            hits.Add(new CaptureLineHit(
                string.Empty, band.Top, height, band.Left, band.Right));
        }
        foreach (SplitBand band in FindOverlaySplitBands(
                     pixels, stride, converted.PixelWidth, converted.PixelHeight))
        {
            int height = band.Bottom - band.Top + 1;
            if (height is < 2 or > 4 ||
                HasAdjacentFrameSides(pixels, stride, converted.PixelWidth,
                    converted.PixelHeight, band.Left, band.Right,
                    band.Top, band.Bottom) ||
                !HasMatchingBackgroundOnBothSides(
                    pixels, stride, converted.PixelWidth, converted.PixelHeight,
                    band.Left, band.Right, band.Top, band.Bottom))
            {
                continue;
            }
            hits.Add(new CaptureLineHit(
                string.Empty, band.Top, height, band.Left, band.Right));
        }
        return hits;
    }

    private static bool IsCompleteSelectionFrame(IEnumerable<HorizontalBand> bands,
        byte[] pixels, int stride, int width, int height, HorizontalBand band)
    {
        if (HasAdjacentFrameSides(pixels, stride, width, height,
                band.Left, band.Right, band.Top, band.Bottom))
        {
            return true;
        }

        foreach (HorizontalBand other in bands)
        {
            int top = Math.Min(band.Top, other.Top);
            int bottom = Math.Max(band.Bottom, other.Bottom);
            if (bottom - top < 20 ||
                Math.Abs(band.Left - other.Left) > 16 ||
                Math.Abs(band.Right - other.Right) > 16)
            {
                continue;
            }

            int firstY = top + 6;
            int lastY = bottom - 6;
            if (firstY < lastY &&
                HasPrimaryVerticalSides(pixels, stride, width, height,
                    band.Left, band.Right, firstY, lastY))
            {
                return true;
            }
        }
        return false;
    }

    private static bool HasAdjacentFrameSides(byte[] pixels, int stride,
        int width, int height, int left, int right, int top, int bottom)
    {
        bool below = HasPrimaryVerticalSides(pixels, stride, width, height,
            left, right, bottom + 4,
            Math.Min(height - 1, bottom + 40));
        bool above = HasPrimaryVerticalSides(pixels, stride, width, height,
            left, right, Math.Max(0, top - 40), top - 4);
        return below || above;
    }

    private static bool HasPrimaryVerticalSides(byte[] pixels, int stride,
        int width, int height, int left, int right, int firstY, int lastY)
    {
        if (firstY >= lastY)
        {
            return false;
        }
        bool exact = HasPrimaryVerticalColumn(pixels, stride, width, height,
                          left, firstY, lastY) &&
                     HasPrimaryVerticalColumn(pixels, stride, width, height,
                          right, firstY, lastY);
        if (exact)
        {
            return true;
        }

        // Modal captures dim the selected frame without changing its blue
        // orientation. Preserve stray-line detection while accepting that
        // complete, dimmed rounded frame.
        return HasDimmedPrimaryVerticalColumn(pixels, stride, width, height,
                   left, firstY, lastY) &&
               HasDimmedPrimaryVerticalColumn(pixels, stride, width, height,
                   right, firstY, lastY);
    }

    private static bool HasPrimaryVerticalColumn(byte[] pixels, int stride,
        int width, int height, int expectedX, int firstY, int lastY)
    {
        int required = Math.Max(1, ((lastY - firstY + 1) * 8) / 10);
        for (int x = Math.Max(0, expectedX - 10);
             x <= Math.Min(width - 1, expectedX + 10); x++)
        {
            int matches = 0;
            for (int y = Math.Max(0, firstY); y <= Math.Min(height - 1, lastY); y++)
            {
                if (IsPrimarySignature(pixels, stride, x, y))
                {
                    matches++;
                }
            }
            if (matches >= required)
            {
                return true;
            }
        }
        return false;
    }

    private static bool HasDimmedPrimaryVerticalColumn(byte[] pixels, int stride,
        int width, int height, int expectedX, int firstY, int lastY)
    {
        int span = lastY - firstY + 1;
        int required = Math.Max(1, span / 2);
        for (int x = Math.Max(0, expectedX - 12);
             x <= Math.Min(width - 1, expectedX + 12); x++)
        {
            int matches = 0;
            for (int y = Math.Max(0, firstY); y <= Math.Min(height - 1, lastY); y++)
            {
                int offset = (y * stride) + (x * 4);
                int blue = pixels[offset];
                int green = pixels[offset + 1];
                int red = pixels[offset + 2];
                if (pixels[offset + 3] == 0xFF &&
                    blue >= 0x78 &&
                    blue - red >= 0x23 &&
                    blue - green >= 0x14 &&
                    red <= 0x80)
                {
                    matches++;
                }
            }
            if (matches >= required)
            {
                return true;
            }
        }
        return false;
    }

    private static IEnumerable<(int Left, int Right)> PrimaryRuns(
        byte[] pixels, int stride, int width, int y, int minimumRun)
    {
        int start = -1;
        for (int x = 0; x <= width; x++)
        {
            bool primary = x < width && IsPrimarySignature(pixels, stride, x, y);
            if (primary && start < 0)
            {
                start = x;
            }
            else if (!primary && start >= 0)
            {
                if (x - start >= minimumRun)
                {
                    yield return (start, x - 1);
                }
                start = -1;
            }
        }
    }

    private static bool HasMatchingBackgroundOnBothSides(byte[] pixels, int stride,
        int width, int height, HorizontalBand band)
        => HasMatchingBackgroundOnBothSides(
            pixels, stride, width, height, band.Left, band.Right, band.Top, band.Bottom);

    private static bool HasMatchingBackgroundOnBothSides(byte[] pixels, int stride,
        int width, int height, int left, int right, int top, int bottom)
    {
        int below = bottom + 3;
        if (top <= 0 || below >= height)
        {
            return false;
        }
        int middle = left + ((right - left) / 2);
        return SameColor(pixels, stride, middle, top - 1,
                   pixels, stride, middle, below, tolerance: 6) &&
               !IsPrimarySignature(pixels, stride, middle, below);
    }

    private static IEnumerable<SplitBand> FindOverlaySplitBands(
        byte[] pixels, int stride, int width, int height)
    {
        List<SplitBand> bands = [];
        for (int y = 1; y < height - 3; y++)
        {
            List<(int Left, int Right)> runs =
                PrimaryRuns(pixels, stride, width, y, minimumRun: 90).ToList();
            for (int first = 0; first < runs.Count; first++)
            {
                for (int second = first + 1; second < runs.Count; second++)
                {
                    int span = runs[second].Right - runs[first].Left + 1;
                    int painted = (runs[first].Right - runs[first].Left + 1) +
                                  (runs[second].Right - runs[second].Left + 1);
                    if (span < width * 7 / 10 || painted < span * 3 / 10)
                    {
                        continue;
                    }
                    SplitBand? prior = bands.LastOrDefault(band =>
                        band.Bottom == y - 1 &&
                        Math.Abs(band.Left - runs[first].Left) <= 16 &&
                        Math.Abs(band.Right - runs[second].Right) <= 16);
                    if (prior is null)
                    {
                        bands.Add(new SplitBand(
                            runs[first].Left, runs[second].Right, y, y));
                    }
                    else
                    {
                        prior.Bottom = y;
                    }
                }
            }
        }
        return bands;
    }

    private static bool IsPrimarySignature(byte[] pixels, int stride, int x, int y)
    {
        int offset = (y * stride) + (x * 4);
        int blue = pixels[offset];
        int green = pixels[offset + 1];
        int red = pixels[offset + 2];
        return pixels[offset + 3] == 0xFF &&
               blue >= 0x78 &&
               blue - red >= 0x50 &&
               blue - green >= 0x30 &&
               red <= 0x64;
    }

    private static bool SameColor(byte[] first, int firstStride, int firstX, int firstY,
        byte[] second, int secondStride, int secondX, int secondY, int tolerance)
    {
        int firstOffset = (firstY * firstStride) + (firstX * 4);
        int secondOffset = (secondY * secondStride) + (secondX * 4);
        for (int channel = 0; channel < 4; channel++)
        {
            if (Math.Abs(first[firstOffset + channel] -
                         second[secondOffset + channel]) > tolerance)
            {
                return false;
            }
        }
        return true;
    }

    private sealed class HorizontalBand(int left, int right, int top, int bottom)
    {
        public int Left { get; } = left;
        public int Right { get; } = right;
        public int Top { get; } = top;
        public int Bottom { get; set; } = bottom;
    }

    private sealed class SplitBand(int left, int right, int top, int bottom)
    {
        public int Left { get; } = left;
        public int Right { get; } = right;
        public int Top { get; } = top;
        public int Bottom { get; set; } = bottom;
    }

    private sealed record CaptureLineHit(
        string Path, int Top, int Height, int Left, int Right);

    private readonly record struct ColorBytes(byte Red, byte Green, byte Blue);
}
