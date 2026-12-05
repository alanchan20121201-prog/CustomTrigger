using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CustomTrigger.Editing;
using CustomTrigger.Models;
using CustomTrigger.UI;
using WpfPath = System.Windows.Shapes.Path;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;
using WpfSize = System.Windows.Size;
using WpfTextBox = System.Windows.Controls.TextBox;
using MediaColor = System.Windows.Media.Color;

namespace CustomTrigger.Tests;

internal static partial class Program
{
    private static Task TestRc5AuditContractsAsync()
    {
        string root = FindProjectRoot();
        string tokens = File.ReadAllText(Path.Combine(root, "src", "CustomTrigger",
            "Themes", "SemanticTokens.xaml"));
        string editorXaml = File.ReadAllText(Path.Combine(root, "src", "CustomTrigger",
            "RuleEditorWindow.xaml"));
        string editorCode = File.ReadAllText(Path.Combine(root, "src", "CustomTrigger",
            "RuleEditorWindow.xaml.cs"));
        string mainCode = File.ReadAllText(Path.Combine(root, "src", "CustomTrigger",
            "MainWindow.xaml.cs"));

        Equal(248d, M15DesignSystem.TriggerParameterWideWidth);
        Equal(126d, M15DesignSystem.TriggerParameterNarrowWidth);
        True(tokens.Contains("x:Key=\"EditorTitleTextBox\"", StringComparison.Ordinal) &&
             tokens.Contains("Property=\"IsMouseOver\"", StringComparison.Ordinal) &&
             tokens.Contains("Property=\"IsKeyboardFocused\"", StringComparison.Ordinal) &&
             editorXaml.Contains("Style=\"{StaticResource EditorTitleTextBox}\"",
                 StringComparison.Ordinal),
            "The editor title must use hover/focus-only 1px chrome.");
        True(tokens.Contains("<Setter Property=\"Padding\" Value=\"10,4\" />",
                 StringComparison.Ordinal) &&
             tokens.Contains("Padding=\"{TemplateBinding Padding}\"",
                 StringComparison.Ordinal),
            "TextBox content padding must be applied inside shared chrome.");
        True(editorCode.Contains("MediaColor.FromRgb(109, 74, 216)", StringComparison.Ordinal),
            "Control-flow panel items must use #6D4AD8.");
        True(mainCode.Contains("card.PreviewMouseLeftButtonUp", StringComparison.Ordinal) &&
             mainCode.Contains("TryOpenRuleCardFromKeyboard", StringComparison.Ordinal) &&
             mainCode.Contains("grid.Background = Brushes.Transparent", StringComparison.Ordinal),
            "Whole-card click and keyboard activation routing is incomplete.");

        Rule notify = RuntimeNotifyRule("r_a32", new string('x', 200),
            sound: "default");
        Equal("default", notify.Blocks[0].Params["sound"]?.ToString());

        using TestArea area = new("rc5-audit-ui");
        using AppController controller = CreateRc4Controller(area, CaptureFixture.Rules());
        RunOnSta(() =>
        {
            EnsureTestApplication();
            WpfTextBox single = new()
            {
                Text = "30",
                Width = M15DesignSystem.TriggerParameterNarrowWidth,
                Height = M15DesignSystem.FieldHeight,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            single.Style = (Style)System.Windows.Application.Current.FindResource(typeof(WpfTextBox));
            single.ApplyTemplate();
            single.Measure(new WpfSize(single.Width, single.Height));
            single.Arrange(new WpfRect(0, 0, single.Width, single.Height));
            single.UpdateLayout();
            ScrollViewer host = single.Template.FindName("PART_ContentHost", single)
                as ScrollViewer ?? throw new InvalidOperationException("Single-line host was not realized.");
            True(host.ActualHeight >= 20,
                $"The 32px single-line field host is vertically clipped ({host.ActualHeight:0.##}).");

            WpfTextBox multiline = new()
            {
                Text = "line one\nline two",
                Width = 520,
                Height = 80,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalContentAlignment = VerticalAlignment.Top
            };
            multiline.Style =
                (Style)System.Windows.Application.Current.FindResource(typeof(WpfTextBox));
            multiline.ApplyTemplate();
            multiline.Measure(new WpfSize(multiline.Width, multiline.Height));
            multiline.Arrange(new WpfRect(0, 0, multiline.Width, multiline.Height));
            multiline.UpdateLayout();
            ScrollViewer multilineHost = multiline.Template.FindName("PART_ContentHost", multiline)
                as ScrollViewer ?? throw new InvalidOperationException("Multiline host was not realized.");
            True(multilineHost.ActualHeight >= 37 &&
                 multilineHost.VerticalAlignment == VerticalAlignment.Top,
                $"Multiline field padding/alignment is clipped or off-center " +
                $"(host={multilineHost.ActualHeight:0.##}, alignment={multilineHost.VerticalAlignment}).");

            MainWindow main = new(controller);
            RuleEditorWindow? createdEditor = null;
            int openCount = 0;
            main.EditorFactory = (openedRule, initialTab) =>
            {
                openCount++;
                createdEditor = new RuleEditorWindow(controller, openedRule, initialTab);
                return createdEditor;
            };
            FrameworkElement mainRoot = (FrameworkElement)main.Content;
            mainRoot.Measure(new WpfSize(1180, 760));
            mainRoot.Arrange(new WpfRect(0, 0, 1180, 760));
            mainRoot.UpdateLayout();
            ScrollableCard card = main.RuleCardsSnapshot[0];
            True(VisualDescendants<System.Windows.Shapes.Rectangle>(card).Any(shape =>
                    shape.Fill == System.Windows.Media.Brushes.Transparent &&
                    shape.HorizontalAlignment == System.Windows.HorizontalAlignment.Stretch &&
                    shape.VerticalAlignment == System.Windows.VerticalAlignment.Stretch),
                "The card must contain a full-surface transparent hit-test layer.");
            True(main.TryOpenRuleCardEditor(card),
                "The card preview activation contract did not construct the editor window.");
            Equal(1, openCount);
            True(createdEditor is not null, "The card click did not construct the editor window.");
            True(main.TryOpenRuleCardFromKeyboard(card, Key.Enter),
                "The card keyboard contract did not construct the editor window.");
            Equal(2, openCount);

            Rule triggerRule = CaptureFixture.Rules()[0].Clone();
            RuleEditorWindow triggerEditor = new(controller, triggerRule);
            triggerEditor.PrepareCaptureState(null, openTriggerParameters: true);
            FrameworkElement triggerRoot = (FrameworkElement)triggerEditor.Content;
            triggerRoot.Measure(new WpfSize(1180, 760));
            triggerRoot.Arrange(new WpfRect(0, 0, 1180, 760));
            triggerRoot.UpdateLayout();
            Grid parameterGrid = triggerEditor.TriggerParameterGrid
                ?? throw new InvalidOperationException("Trigger parameter grid was not built.");
            Equal(248d, parameterGrid.ColumnDefinitions[0].Width.Value);
            Equal(126d, parameterGrid.ColumnDefinitions[1].Width.Value);
            Approximate(248d, parameterGrid.ColumnDefinitions[0].ActualWidth, 0.5);
            Approximate(126d, parameterGrid.ColumnDefinitions[1].ActualWidth, 0.5);
            WpfTextBox[] parameterBoxes = VisualDescendants<WpfTextBox>(parameterGrid).ToArray();
            Approximate(248d, parameterBoxes[0].ActualWidth, 0.5);
            Approximate(126d, parameterBoxes[1].ActualWidth, 0.5);
            True(triggerEditor.NameTextBox.BorderBrush is SolidColorBrush
                 {
                     Color.A: 0
                 },
                "The editor title must have no persistent visible input border.");

            RuleEditorWindow panelEditor = new(controller, CaptureFixture.Rules()[0].Clone());
            panelEditor.PrepareCapturePlusPanel("等待");
            FrameworkElement panelRoot = (FrameworkElement)panelEditor.Content;
            panelRoot.Measure(new WpfSize(1180, 760));
            panelRoot.Arrange(new WpfRect(0, 0, 1180, 760));
            panelRoot.UpdateLayout();
            True(VisualDescendants<WpfPath>(panelRoot).Any(path =>
                    path.Stroke is SolidColorBrush brush &&
                    brush.Color == MediaColor.FromRgb(109, 74, 216)),
                "Waiting in the plus panel must render control-flow purple #6D4AD8.");

            Rule soundRule = CaptureFixture.Rules()[0].Clone();
            RuleEditorWindow soundEditor = new(controller, soundRule);
            soundEditor.PrepareCaptureState(null, openTriggerParameters: false);
            FrameworkElement soundRoot = (FrameworkElement)soundEditor.Content;
            soundRoot.Measure(new WpfSize(1180, 760));
            soundRoot.Arrange(new WpfRect(0, 0, 1180, 760));
            soundRoot.UpdateLayout();
            True(VisualDescendants<TextBlock>(soundRoot)
                    .Any(text => text.Text == "聲音：未設定"),
                "An empty notification sound must render 未設定.");

            RuleEditorWindow notificationParameters = new(controller, notify);
            notificationParameters.PrepareCaptureState(notify.Blocks[0].Id,
                openTriggerParameters: false);
            FrameworkElement parameterRoot = (FrameworkElement)notificationParameters.Content;
            parameterRoot.Measure(new WpfSize(1180, 760));
            parameterRoot.Arrange(new WpfRect(0, 0, 1180, 760));
            parameterRoot.UpdateLayout();
            System.Windows.Controls.ComboBox soundCombo =
                VisualDescendants<System.Windows.Controls.ComboBox>(parameterRoot)
                .Single(combo => AutomationProperties.GetName(combo) == "聲音");
            Equal("default", (soundCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString());
            Equal("預設", (soundCombo.SelectedItem as ComboBoxItem)?.Content?.ToString());

            RuleEditorWindow responsive = new(controller, notify);
            FrameworkElement responsiveRoot = (FrameworkElement)responsive.Content;
            responsiveRoot.Measure(new WpfSize(900, 600));
            responsiveRoot.Arrange(new WpfRect(0, 0, 900, 600));
            responsiveRoot.UpdateLayout();
            ScrollableCard notifyCard = VisualDescendants<ScrollableCard>(responsive.BlocksPanel)
                .Single();
            AdaptiveChipPanel chipPanel =
                VisualDescendants<AdaptiveChipPanel>(notifyCard).Single();
            Equal(4, chipPanel.Children.Count);
            True(chipPanel.Children.OfType<FrameworkElement>()
                    .Select(child => child.TranslatePoint(new WpfPoint(0, 0), chipPanel).Y)
                    .Distinct()
                    .Count() >= 2,
                "Notification's title/content/sound chips must occupy a second line at 900px.");
            True(VisualDescendants<TextBlock>(chipPanel)
                    .Any(text => text.Text == "聲音：預設"),
                "Complete Notification parameters must expose the frozen sound chip.");
            True(notifyCard.ActualHeight is >= 63 and <= 65,
                $"The two-line Notification row must be 64px, not {notifyCard.ActualHeight:0.##} " +
                $"(desired={notifyCard.DesiredSize.Height:0.##}, " +
                $"chips={chipPanel.DesiredSize.Height:0.##}/{chipPanel.ActualHeight:0.##}).");

            BlockDropTarget rootTarget = new(
                new BlockSequenceAddress(null, BlockSequenceKind.Root), 1);
            BlockDropTarget bodyTarget = new(
                new BlockSequenceAddress("drag_container", BlockSequenceKind.Body), 0);
            Equal("Editor.Sequence.Root.1",
                RuleEditorWindow.DropTargetAutomationId(rootTarget));
            Equal("Editor.Sequence.Block.drag_container.Body.0",
                RuleEditorWindow.DropTargetAutomationId(bodyTarget));
            DropTargetMarkerHit rootFront = new(
                new BlockDropTarget(new BlockSequenceAddress(null, BlockSequenceKind.Root), 0),
                new WpfRect(0, 97, 920, 4));
            DropTargetMarkerHit rootSecond = new(
                new BlockDropTarget(new BlockSequenceAddress(null, BlockSequenceKind.Root), 1),
                new WpfRect(0, 145, 920, 4));
            Equal(rootFront.Target, RuleEditorWindow.ResolveMarkerDropTarget(
                new WpfPoint(460, 99), [rootFront, rootSecond]));
            Equal(rootSecond.Target, RuleEditorWindow.ResolveMarkerDropTarget(
                new WpfPoint(460, 147), [rootFront, rootSecond]));
            True(VisualDescendants<DropTargetMarker>(responsive.BlocksPanel).Any(marker =>
                    AutomationProperties.GetAutomationId(marker) == "Editor.Sequence.Root.0"),
                "Root drop markers must expose stable AutomationIds.");
        });
        return Task.CompletedTask;
    }

    private static Rule RuntimeNotifyRule(string id, string body, string? sound)
    {
        Rule rule = CaptureFixture.Rules()[0].Clone();
        rule.Id = id;
        rule.Name = "Long notification";
        StepDefinition notify = BlockEditorModel.NewBlock(RuleTypes.Notify);
        notify.Params["title"] = "起床";
        notify.Params["body"] = body;
        if (sound is null)
        {
            notify.Params.Remove("sound");
        }
        else
        {
            notify.Params["sound"] = sound;
        }
        rule.Blocks = [notify];
        return rule;
    }

    private static ScrollableCard? FindAncestorCard(DependencyObject source)
    {
        DependencyObject? current = source;
        while (current is not null)
        {
            if (current is ScrollableCard card)
            {
                return card;
            }
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

}
