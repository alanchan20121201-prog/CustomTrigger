using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using CustomTrigger.Editing;
using CustomTrigger.Models;
using CustomTrigger.Services;
using CustomTrigger.UI;
using WpfBorder = System.Windows.Controls.Border;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;
using WpfSize = System.Windows.Size;

namespace CustomTrigger.Tests;

internal static partial class Program
{
    private const double Rc12FixtureEditorWidth = 900;
    private const double Rc12FixtureEditorHeight = 600;
    private const double Rc12TitleWidth = 32;
    private const double Rc12ChipWidth = 200;

    private static Task TestRc12OverflowTitleSlotAsync()
    {
        using TestArea area = new("rc12-d-m15-04");
        Rule rule = CaptureFixture.Rules()[0].Clone();
        rule.Blocks =
        [
            new StepDefinition
            {
                Id = "rc12_overwide",
                Type = RuleTypes.Notify,
                Params = new JsonObject
                {
                    ["title"] = new string('T', 120),
                    ["body"] = new string('B', 200),
                    ["sound"] = new string('S', 160)
                },
                OnError = OnErrorPolicies.Stop
            }
        ];
        using AppController controller = CreateRc4Controller(area, [rule]);

        RunOnSta(() =>
        {
            EnsureTestApplication();

            RuleEditorWindow editor = new(controller, rule.Clone());
            FrameworkElement root = (FrameworkElement)editor.Content;
            LayoutAt(root, Rc12FixtureEditorWidth, Rc12FixtureEditorHeight);
            ScrollableCard card = Card(root, "rc12_overwide");
            AdaptiveChipPanel production =
                VisualDescendants<AdaptiveChipPanel>(card).Single();
            Equal(64d, card.ActualHeight);
            True(production.ActualWidth > M15DesignSystem.ChipLineCapacity,
                $"The frozen 900-width editor exposed an unexpected chip-panel width " +
                $"{production.ActualWidth:F2} DIP.");
            double fixtureWidth = production.ActualWidth;
            editor.Close();

            Rc12ChipFixture ordinary = BuildRc12Fixture(fixtureWidth,
                overflow: false);
            Rc12ChipFixture overflow = BuildRc12Fixture(fixtureWidth,
                overflow: true);

            Equal(64d, ordinary.Panel.DesiredSize.Height);
            Equal(64d, overflow.Panel.DesiredSize.Height);
            True(overflow.Panel.OverflowCount > 0 &&
                 overflow.Panel.OverflowText ==
                 $"+{overflow.Panel.OverflowCount}",
                $"The +N fixture must expose its hidden count; " +
                $"text='{overflow.Panel.OverflowText}', " +
                $"hidden={overflow.Panel.OverflowCount}.");

            WpfRect ordinaryTitle = BoundsIn(ordinary.Title, ordinary.Panel);
            WpfRect overflowTitle = BoundsIn(overflow.Title, overflow.Panel);
            Equal(ordinaryTitle.X, overflowTitle.X);
            Equal(ordinaryTitle.Y, overflowTitle.Y);
            Equal(ordinaryTitle.Width, overflowTitle.Width);
            Equal(ordinaryTitle.Height, overflowTitle.Height);
            Equal(0d, overflowTitle.X);

            WpfBorder overflowIndicator = overflow.Panel.Children.OfType<WpfBorder>()
                .Single(child => Equals(child.Tag, "BlockChipOverflow"));
            WpfRect overflowBounds = BoundsIn(overflowIndicator, overflow.Panel);
            WpfBorder overflowVisual = overflowIndicator.Child as WpfBorder ??
                throw new InvalidOperationException(
                    "The +N indicator must retain its visible chip surface.");
            WpfRect overflowVisualBounds =
                BoundsIn(overflowVisual, overflow.Panel);
            Equal(Visibility.Visible, overflowIndicator.Visibility);
            True(overflowBounds.Width > 0 && overflowBounds.Height > 0 &&
                 overflowVisualBounds.Width > 0 &&
                 overflowVisualBounds.Height > 0 &&
                 overflowBounds.X >= overflow.Panel.ActualWidth / 2 &&
                 overflowBounds.Y >= M15DesignSystem.MinimumHitTarget &&
                 overflowBounds.X >= 0 &&
                 overflowBounds.Y >= 0 &&
                 overflowBounds.Right <= overflow.Panel.ActualWidth &&
                 overflowBounds.Bottom <= overflow.Panel.ActualHeight,
                $"The +N badge must remain visible and unclipped in the right-side " +
                $"second-row overflow region; panel={overflow.Panel.ActualWidth:F2}x" +
                $"{overflow.Panel.ActualHeight:F2}, badge={overflowBounds}.");
            True(!overflowBounds.IntersectsWith(overflowTitle),
                "The +N badge must not occupy the title slot.");

            for (int index = 0; index < 5; index++)
            {
                WpfRect ordinaryChip = BoundsIn(ordinary.Chips[index], ordinary.Panel);
                WpfRect overflowChip = BoundsIn(overflow.Chips[index], overflow.Panel);
                Equal(Visibility.Visible, overflow.Chips[index].Visibility);
                Equal(ordinaryChip.X, overflowChip.X);
                Equal(ordinaryChip.Y, overflowChip.Y);
                Equal(ordinaryChip.Width, overflowChip.Width);
                Equal(ordinaryChip.Height, overflowChip.Height);

                WpfBorder ordinaryVisual = ordinary.Chips[index].Child as WpfBorder ??
                    throw new InvalidOperationException(
                        "The ordinary fixture chip lost its visible surface.");
                WpfBorder overflowChipVisual =
                    overflow.Chips[index].Child as WpfBorder ??
                    throw new InvalidOperationException(
                        "The overflow fixture chip lost its visible surface.");
                WpfRect ordinaryVisualBounds =
                    BoundsIn(ordinaryVisual, ordinary.Panel);
                WpfRect overflowVisualChipBounds =
                    BoundsIn(overflowChipVisual, overflow.Panel);
                Equal(ordinaryVisualBounds.X, overflowVisualChipBounds.X);
                Equal(ordinaryVisualBounds.Y, overflowVisualChipBounds.Y);
                Equal(ordinaryVisualBounds.Width, overflowVisualChipBounds.Width);
                Equal(ordinaryVisualBounds.Height, overflowVisualChipBounds.Height);
                True(!overflowVisualBounds.IntersectsWith(overflowVisualChipBounds),
                    $"The visible +N badge {overflowVisualBounds} overlaps visible " +
                    $"chip {index} at {overflowVisualChipBounds}.");
            }

            Console.WriteLine(
                $"      frozen 900 editor: panel-width={fixtureWidth:F1} DIP; " +
                $"name-start={ordinaryTitle.X:F1}/{overflowTitle.X:F1} DIP; " +
                $"row-height=40/64; +N={overflowBounds.X:F1},{overflowBounds.Y:F1} " +
                $"{overflowBounds.Width:F1}x{overflowBounds.Height:F1} DIP");
        });
        return Task.CompletedTask;
    }

    private static Rc12ChipFixture BuildRc12Fixture(double width, bool overflow)
    {
        AdaptiveChipPanel panel = new()
        {
            Width = width,
            ClipToBounds = true
        };
        if (overflow)
        {
            // rc11 inserted the indicator first. The panel must identify its title
            // explicitly rather than relying on visual-child order.
            panel.EnableOverflowIndicator();
        }

        TextBlock title = new()
        {
            Text = "Notification",
            Width = Rc12TitleWidth,
            Height = M15DesignSystem.ChipHeight,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold
        };
        panel.Children.Add(title);

        List<WpfBorder> chips = [];
        int chipCount = overflow ? 10 : 6;
        for (int index = 0; index < chipCount; index++)
        {
            WpfBorder chip = new()
            {
                Tag = "RC12FixtureChip",
                Width = Rc12ChipWidth,
                Height = M15DesignSystem.MinimumHitTarget,
                Child = new WpfBorder
                {
                    Tag = "RC12FixtureChipVisual",
                    Height = M15DesignSystem.ChipHeight
                }
            };
            chips.Add(chip);
            panel.Children.Add(chip);
        }

        panel.Measure(new WpfSize(width, double.PositiveInfinity));
        panel.Arrange(new WpfRect(0, 0, width, panel.DesiredSize.Height));
        panel.UpdateLayout();
        return new Rc12ChipFixture(panel, title, chips);
    }

    private static WpfRect BoundsIn(FrameworkElement element, FrameworkElement panel)
    {
        WpfPoint topLeft = element.TranslatePoint(new WpfPoint(0, 0), panel);
        return new WpfRect(topLeft.X, topLeft.Y,
            element.ActualWidth, element.ActualHeight);
    }

    private sealed record Rc12ChipFixture(
        AdaptiveChipPanel Panel,
        TextBlock Title,
        IReadOnlyList<WpfBorder> Chips);
}
