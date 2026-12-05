using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Xml.Linq;
using CustomTrigger.Editing;
using CustomTrigger.Execution;
using CustomTrigger.Infrastructure;
using CustomTrigger.Models;
using CustomTrigger.Services;
using CustomTrigger.Triggers;
using CustomTrigger.UI;
using WpfApplication = System.Windows.Application;
using WpfComboBox = System.Windows.Controls.ComboBox;
using IoPath = System.IO.Path;
using WpfPath = System.Windows.Shapes.Path;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;
using WpfSize = System.Windows.Size;

namespace CustomTrigger.Tests;

internal static partial class Program
{
    private static Task TestRc4AuditContractsAsync()
    {
        string root = FindProjectRoot();
        string xamlPath = IoPath.Combine(root, "src", "CustomTrigger", "Themes", "Icons.xaml");
        XDocument iconDocument = XDocument.Load(xamlPath);
        XNamespace xNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";
        HashSet<string> integrated = iconDocument.Descendants()
            .Where(element => element.Name.LocalName == "GeometryGroup")
            .Select(element => element.Attribute(xNamespace + "Key")?.Value ?? "")
            .Where(key => key.StartsWith("Lucide.", StringComparison.Ordinal))
            .Select(key => key["Lucide.".Length..])
            .ToHashSet(StringComparer.Ordinal);
        string[] baselined = Directory.EnumerateFiles(IoPath.Combine(root, "mockups", "icons"),
                "*.svg")
            .Select(IoPath.GetFileNameWithoutExtension)
            .Where(name => name is not null)
            .Select(name => name!)
            .Order(StringComparer.Ordinal)
            .ToArray();
        Equal(baselined.Length + 1, integrated.Count);
        foreach (string name in baselined)
        {
            True(integrated.Contains(name), $"Missing baseline Lucide icon {name}.");
        }

        string license = File.ReadAllText(IoPath.Combine(root, "LICENSE-THIRD-PARTY.md"));
        True(license.Contains("Lucide", StringComparison.Ordinal) &&
             license.Contains("0.468.0", StringComparison.Ordinal) &&
             license.Contains("ISC License", StringComparison.Ordinal) &&
             license.Contains("MIT License", StringComparison.Ordinal),
            "The packaged Lucide/Feather license notice is incomplete.");

        string mainXaml = File.ReadAllText(IoPath.Combine(root, "src", "CustomTrigger",
            "MainWindow.xaml"));
        string mainCode = File.ReadAllText(IoPath.Combine(root, "src", "CustomTrigger",
            "MainWindow.xaml.cs"));
        string editorXaml = File.ReadAllText(IoPath.Combine(root, "src", "CustomTrigger",
            "RuleEditorWindow.xaml"));
        string editorCode = File.ReadAllText(IoPath.Combine(root, "src", "CustomTrigger",
            "RuleEditorWindow.xaml.cs"));
        string historyXaml = File.ReadAllText(IoPath.Combine(root, "src", "CustomTrigger",
            "HistoryWindow.xaml"));
        string historyCode = File.ReadAllText(IoPath.Combine(root, "src", "CustomTrigger",
            "HistoryWindow.xaml.cs"));
        string tokens = File.ReadAllText(IoPath.Combine(root, "src", "CustomTrigger", "Themes",
            "SemanticTokens.xaml"));
        string project = File.ReadAllText(IoPath.Combine(root, "src", "CustomTrigger",
            "CustomTrigger.csproj"));
        string globalJson = File.ReadAllText(IoPath.Combine(root, "global.json"));
        string buildRelease = File.ReadAllText(IoPath.Combine(root, "BUILD-RELEASE.md"));

        True(globalJson.Contains("\"version\": \"10.0.401\"", StringComparison.Ordinal) &&
             globalJson.Contains("\"rollForward\": \"disable\"", StringComparison.Ordinal) &&
             project.Contains("<Deterministic>true</Deterministic>", StringComparison.Ordinal) &&
             project.Contains("<ContinuousIntegrationBuild>true</ContinuousIntegrationBuild>",
                 StringComparison.Ordinal) &&
             project.Contains("<IncrementalBuild>false</IncrementalBuild>",
                 StringComparison.Ordinal) == false &&
             project.Contains("<DebugType>None</DebugType>", StringComparison.Ordinal) &&
             project.Contains("<DebugSymbols>false</DebugSymbols>", StringComparison.Ordinal) &&
             project.Contains("<InformationalVersion>1.1.0</InformationalVersion>",
                 StringComparison.Ordinal),
            "The pinned deterministic build metadata controls are incomplete.");
        True(buildRelease.Contains("dist\\CustomTrigger-m15-rc4", StringComparison.Ordinal) &&
             buildRelease.Contains("-p:EnableSourceLink=false", StringComparison.Ordinal) &&
             buildRelease.Contains("-p:PathMap=\"$repo=/source\"", StringComparison.Ordinal) &&
             buildRelease.Contains("clean-rc4-build.ps1", StringComparison.Ordinal),
            "BUILD-RELEASE must contain the complete clean reproducible rc4 command.");

        True(mainXaml.Contains("Tag=\"搜尋捷徑\"", StringComparison.Ordinal) &&
             mainXaml.Contains("Lucide.search", StringComparison.Ordinal) &&
             mainXaml.Contains("Width=\"224\" Height=\"36\"", StringComparison.Ordinal),
            "Main search must retain the 224x36 audited field with a Lucide magnifier and placeholder.");
        True(mainXaml.Contains("HorizontalGap=\"18\" VerticalGap=\"18\"",
                 StringComparison.Ordinal) &&
             mainXaml.Contains("MaxWidth=\"{StaticResource RuleContentMaxWidth}\"",
                 StringComparison.Ordinal) &&
             !mainCode.Contains("Margin = new Thickness(0, 0, 18, 18)",
                 StringComparison.Ordinal),
            "The rule grid must use audited 1040 content, 334-effective card width, and 18px gaps.");
        True(mainCode.Contains("BorderThickness = new Thickness(1)", StringComparison.Ordinal) &&
             mainCode.Contains("LastResult is RunResults.Failed", StringComparison.Ordinal) &&
             mainCode.Contains("\"triangle-alert\"", StringComparison.Ordinal) &&
             mainCode.Contains("FontWeights.Medium", StringComparison.Ordinal),
            "Card 3 state must be explained by the 22px failure pill without the 2px danger border.");
        True(mainXaml.Contains("Canvas Width=\"250\" Height=\"160\"",
                 StringComparison.Ordinal) &&
             mainXaml.Contains("Lucide.wifi", StringComparison.Ordinal) &&
             mainXaml.Contains("Lucide.check", StringComparison.Ordinal) &&
             mainXaml.Contains("Orientation=\"Vertical\"", StringComparison.Ordinal) &&
             mainXaml.Contains("Margin=\"0,16,0,0\"", StringComparison.Ordinal),
            "The 250x160 line-art empty state or its vertical actions are incomplete.");
        True(!mainXaml.Contains("RuleSearchTextBox\" Width=\"280\"", StringComparison.Ordinal) &&
             !mainCode.Contains("Text = TriggerIcon", StringComparison.Ordinal),
            "Main text badges or the unaudited bare search field remain.");

        True(editorXaml.Contains("Text=\"觸發器\"", StringComparison.Ordinal) &&
             editorXaml.Contains("Text=\"動作\"", StringComparison.Ordinal) &&
             editorXaml.Contains("TextTrimming=\"CharacterEllipsis\"",
                 StringComparison.Ordinal) &&
             editorXaml.Contains("Canvas.Left", StringComparison.Ordinal) == false,
            "Editor section labels and the non-overlapping single-line title contract are incomplete.");
        True(editorXaml.Contains("x:Name=\"PanelTabs\"", StringComparison.Ordinal) &&
             editorXaml.Contains("SegmentedTabControl", StringComparison.Ordinal) &&
             editorXaml.Contains("Tag=\"搜尋積木\"", StringComparison.Ordinal) &&
             editorXaml.Contains("Margin=\"24,0,24,24\"", StringComparison.Ordinal),
            "Panel segmented tabs, search placeholder, or 24px toast offset is incomplete.");
        True(editorXaml.Contains("Text=\"0 塊 · 1 層\"", StringComparison.Ordinal) &&
             editorXaml.Contains("Text=\"觸發器：尚未選擇\"", StringComparison.Ordinal) &&
             editorCode.Contains("SaveStateText.Text", StringComparison.Ordinal) &&
             editorCode.Contains("BlockCountText.Text", StringComparison.Ordinal),
            "Editor status bar still duplicates the save state instead of left state/right trigger summary.");
        True(editorCode.Contains("TriggerParameterWideWidth", StringComparison.Ordinal) &&
             editorCode.Contains("TriggerParameterNarrowWidth", StringComparison.Ordinal) &&
             editorCode.Contains("Grid fields = new()", StringComparison.Ordinal) &&
             editorCode.Contains("LucideIcons.TriggerIcon", StringComparison.Ordinal) &&
             editorCode.Contains("LucideIcons.BlockIcon", StringComparison.Ordinal) &&
             editorCode.Contains("Editor.Trigger.Change", StringComparison.Ordinal),
            "248/126 trigger parameters, Lucide editor icons, or trigger-change affordance are incomplete.");
        True(tokens.Contains("TargetType=\"ComboBox\"", StringComparison.Ordinal) &&
             tokens.Contains("CornerRadius=\"{StaticResource RadiusSm}\"",
                 StringComparison.Ordinal) &&
             tokens.Contains("PART_Popup", StringComparison.Ordinal) &&
             tokens.Contains("x:Key=\"SegmentedTabControl\"", StringComparison.Ordinal) &&
             tokens.Contains("x:Key=\"ChipButton\"", StringComparison.Ordinal) &&
             tokens.Contains("Value=\"{StaticResource SurfaceAltBrush}\"",
                 StringComparison.Ordinal),
            "Flat ComboBox, segmented tabs, or audited chip styling is incomplete.");

        True(historyXaml.Contains("MaxWidth=\"920\"", StringComparison.Ordinal) &&
             CountOccurrences(historyXaml, "Text=\"執行歷史\"") == 1 &&
             historyCode.Contains("TriggerText(record.Trigger)", StringComparison.Ordinal) &&
             historyCode.Contains("FontWeights.Medium", StringComparison.Ordinal),
            "History width, duplicate H1, human-readable source, or status-pill contract is incomplete.");
        Equal("USB", HistoryWindow.TriggerText(RuleTypes.Usb));
        Equal("時間", HistoryWindow.TriggerText(RuleTypes.Time));
        Equal("Wi-Fi", HistoryWindow.TriggerText(RuleTypes.Wifi));
        Equal("手動執行", HistoryWindow.SourceText("manual"));

        string capture = File.ReadAllText(IoPath.Combine(root, "src", "CustomTrigger", "UI",
            "VisualCaptureService.cs"));
        True(capture.Contains("Id = \"rc5-v1\"", StringComparison.Ordinal) &&
             capture.Contains("mode=offscreen-render-target-bitmap", StringComparison.Ordinal) &&
             CountOccurrences(capture, "Render(") >= 8,
            "The eight-pair offscreen rc5 capture contract is incomplete.");

        RunOnSta(() =>
        {
            EnsureTestApplication();
            foreach (string name in baselined)
            {
                True(LucideIcons.Geometry(name).Bounds.Width > 0 ||
                     LucideIcons.Geometry(name).Bounds.Height > 0,
                    $"Integrated Lucide geometry {name} is empty.");
            }

            RuleCardGrid grid = new()
            {
                Columns = 3,
                HorizontalGap = 18,
                VerticalGap = 18
            };
            for (int index = 0; index < 3; index++)
            {
                grid.Children.Add(new Border { MinHeight = 146 });
            }
            grid.Measure(new WpfSize(1040, double.PositiveInfinity));
            grid.Arrange(new WpfRect(0, 0, 1040, 146));
            double cardWidth = grid.Children[0].RenderSize.Width;
            double firstGap = grid.Children[1].TranslatePoint(new WpfPoint(0, 0), grid).X -
                              (grid.Children[0].TranslatePoint(new WpfPoint(0, 0), grid).X +
                               cardWidth);
            Approximate((1040d - 36d) / 3d, cardWidth, 0.01);
            Approximate(18d, firstGap, 0.01);
        });

        using TestArea area = new("rc4-audit-ui");
        using AppController controller = CreateRc4Controller(area,
            CaptureFixture.Rules());
        RunOnSta(() =>
        {
            EnsureTestApplication();
            MainWindow main = new(controller);
            FrameworkElement mainRoot = (FrameworkElement)main.Content;
            mainRoot.Measure(new WpfSize(1180, 760));
            mainRoot.Arrange(new WpfRect(0, 0, 1180, 760));
            mainRoot.UpdateLayout();
            Equal(3, main.RuleColumnCount);
            Equal(3, main.RuleCardsSnapshot.Count);
            Equal("搜尋捷徑", main.SearchPlaceholder);
            ScrollableCard failedCard = main.RuleCardsSnapshot[2];
            Equal(1d, failedCard.BorderThickness.Left);
            True(VisualDescendants<WpfPath>(failedCard).Any(),
                "Rule trigger tiles must render Lucide geometry.");
            True(VisualDescendants<TextBlock>(failedCard)
                    .Any(text => text.Text == "失敗"),
                "The failed fixture card must expose a written failure pill.");
            True(VisualDescendants<TextBlock>(failedCard)
                    .All(text => text.Text is not ("TIME" or "Wi-Fi" or "USB")),
                "Main rule tiles must not fall back to text badges.");

            Rule editorRule = CaptureFixture.Rules()[1].Clone();
            RuleEditorWindow editor = new(controller, editorRule);
            editor.PrepareCaptureState(editorRule.Blocks[0].Id, openTriggerParameters: true);
            FrameworkElement editorRoot = (FrameworkElement)editor.Content;
            editorRoot.Measure(new WpfSize(1180, 760));
            editorRoot.Arrange(new WpfRect(0, 0, 1180, 760));
            editorRoot.UpdateLayout();
            True(VisualDescendants<TextBlock>(editorRoot)
                    .Any(text => text.Text == "觸發器") &&
                 VisualDescendants<TextBlock>(editorRoot)
                    .Any(text => text.Text == "動作"),
                "Editor section labels are not rendered.");
            Grid triggerGrid = editor.TriggerParameterGrid
                ?? throw new InvalidOperationException("Trigger parameter grid was not built.");
            Equal(248d, triggerGrid.ColumnDefinitions[0].Width.Value);
            Equal(126d, triggerGrid.ColumnDefinitions[1].Width.Value);
            Approximate(248d, triggerGrid.ColumnDefinitions[0].ActualWidth, 0.5);
            Approximate(126d, triggerGrid.ColumnDefinitions[1].ActualWidth, 0.5);
            Rect titleBounds = editor.NameTextBox.TransformToAncestor(editorRoot)
                .TransformBounds(new WpfRect(0, 0, editor.NameTextBox.ActualWidth,
                    editor.NameTextBox.ActualHeight));
            Rect saveBounds = editor.SaveButton.TransformToAncestor(editorRoot)
                .TransformBounds(new WpfRect(0, 0, editor.SaveButton.ActualWidth,
                    editor.SaveButton.ActualHeight));
            True(titleBounds.Right <= saveBounds.Left,
                "Editor title bounds overlap the trailing primary actions.");
            True(editor.SaveStateText.Text is "已儲存" or "尚未儲存" &&
                 editor.StatusMessageText.Text.StartsWith("觸發器：", StringComparison.Ordinal),
                "Editor status bar must separate save state from the trigger summary.");
            True(VisualDescendants<WpfComboBox>(editorRoot).All(combo => combo.Template is not null),
                "Every editor ComboBox must use the integrated flat template.");

            HistoryWindow history = new(controller);
            history.PrepareCaptureState(CaptureFixture.History(), CaptureFixture.ReferenceNow);
            FrameworkElement historyRoot = (FrameworkElement)history.Content;
            historyRoot.Measure(new WpfSize(1024, 720));
            historyRoot.Arrange(new WpfRect(0, 0, 1024, 720));
            historyRoot.UpdateLayout();
            Approximate(920d, history.HistoryContentGrid.ActualWidth, 0.1);
            string[] historyText = VisualDescendants<TextBlock>(historyRoot)
                .Select(text => text.Text)
                .ToArray();
            True(historyText.Any(text => text.Contains("USB", StringComparison.Ordinal)) &&
                 historyText.Any(text => text.Contains("時間", StringComparison.Ordinal)) &&
                 historyText.Any(text => text.Contains("手動執行", StringComparison.Ordinal)),
                "History must render human-readable triggers and sources.");
            True(historyText.Any(text => text == "成功") &&
                 historyText.Any(text => text == "失敗"),
                "History status pills are not rendered.");
        });
        return Task.CompletedTask;
    }

    private static AppController CreateRc4Controller(TestArea area,
        IReadOnlyList<Rule> rules)
    {
        RuleRepository repository = new(area.Paths);
        RulesDocument document = RuleRepository.CreateDefaultDocument();
        document.Rules.AddRange(rules.Select(rule => rule.Clone()));
        RuleExecutionService execution = NewExecution(area, ImmediateRunner());
        TrayIconService tray = new();
        TriggerRouter router = new(() => document.Rules, execution);
        TriggerCoordinator triggers = new(() => document.Rules, router, execution,
            area.LogStore);
        AppController controller = new(area.Paths, document, area.Settings, repository,
            new SettingsRepository(area.Paths), execution, triggers, tray);
        controller.ReplaceLogStore(area.LogStore);
        return controller;
    }

    private static void EnsureTestApplication()
    {
        if (WpfApplication.Current is null)
        {
            App application = new();
            application.InitializeComponent();
        }
    }

    private static IEnumerable<T> VisualDescendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);
            if (child is T match)
            {
                yield return match;
            }
            foreach (T nested in VisualDescendants<T>(child))
            {
                yield return nested;
            }
        }
    }

    private static int CountOccurrences(string text, string needle)
    {
        int count = 0;
        int index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }
        return count;
    }

    private static void Approximate(double expected, double actual, double tolerance)
    {
        True(Math.Abs(expected - actual) <= tolerance,
            $"Expected {expected:0.###}, got {actual:0.###} (±{tolerance:0.###}).");
    }
}
