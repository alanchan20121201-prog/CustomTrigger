using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Threading;
using CustomTrigger.Editing;
using CustomTrigger.Infrastructure;
using CustomTrigger.Models;
using CustomTrigger.UI;
using WpfRect = System.Windows.Rect;
using WpfSize = System.Windows.Size;

namespace CustomTrigger.Tests;

internal static partial class Program
{
    private static Task TestRc8InstanceStateIsolationAsync()
    {
        string root = Path.Combine(Path.GetTempPath(), "CustomTrigger", "instance-scope");
        string first = Path.Combine(root, "run-A", "data");
        string firstAlias = first + Path.DirectorySeparatorChar;
        string second = Path.Combine(root, "run-B", "data");

        Equal(App.InstanceScope(first), App.InstanceScope(firstAlias));
        True(App.InstanceScope(first) != App.InstanceScope(second),
            "Independent data directories must receive independent named-instance scopes.");
        Equal(16, App.InstanceScope(first).Length);

        AppPaths paths = AppPaths.FromArgs(
            ["--config", first, "--expand-blocks", "depth_0, depth_1,depth_2"], root);
#if DEBUG
        True(paths.EditorExpandedBlockIds.SequenceEqual(
                ["depth_0", "depth_1", "depth_2"]),
            "Verifier expansion IDs must be parsed in deterministic order.");
#else
        Equal(0, paths.EditorExpandedBlockIds.Count);
#endif

        string source = File.ReadAllText(Path.Combine(FindProjectRoot(), "src", "CustomTrigger",
            "App.xaml.cs"));
        True(source.Contains("InstanceScope(paths.DataDirectory)", StringComparison.Ordinal),
            "The named mutex and activation event must be scoped by the active data directory.");
        return Task.CompletedTask;
    }

    private static Task TestRc8DeferredExpansionAndLayoutAsync()
    {
        Rule nested = CaptureFixture.Rules()[0].Clone();
        StepDefinition depth5 = Block("depth_5", RuleTypes.Repeat);
        StepDefinition depth4 = Block("depth_4", RuleTypes.Repeat);
        depth4.Body.Add(depth5);
        StepDefinition depth3 = Block("depth_3", RuleTypes.Repeat);
        depth3.Body.Add(depth4);
        StepDefinition depth2 = Block("depth_2", RuleTypes.Repeat);
        depth2.Body.Add(depth3);
        StepDefinition depth1 = Block("depth_1", RuleTypes.Repeat);
        depth1.Body.Add(depth2);
        StepDefinition depth0 = Block("depth_0", RuleTypes.Repeat);
        depth0.Body.Add(depth1);
        nested.Blocks = [depth0, Block("depth_6_candidate", RuleTypes.Notify)];

        using TestArea area = new("rc8-expansion-layout");
        using AppController controller = CreateRc4Controller(area, CaptureFixture.Rules());
        RunOnSta(() =>
        {
            EnsureTestApplication();
            RuleEditorWindow window = new(controller, nested);
            FrameworkElement root = (FrameworkElement)window.Content;
            Layout(root);

            foreach (string blockId in new[]
                     {
                         "depth_0", "depth_1", "depth_2", "depth_3", "depth_4", "depth_5"
                     })
            {
                int rebuilds = window.CanvasRebuildCount;
                ScrollableCard card = VisualDescendants<ScrollableCard>(root)
                    .Single(candidate =>
                        AutomationProperties.GetAutomationId(candidate) == $"Block.{blockId}");
                card.RequestInvoke();
                Equal(rebuilds, window.CanvasRebuildCount);
                DrainDispatcher(window.Dispatcher);
                Equal(rebuilds, window.CanvasRebuildCount);
                Equal(blockId, window.SelectedBlockId);
                Layout(root);
            }

            List<DropTargetMarker> markers =
                VisualDescendants<DropTargetMarker>(root).ToList();
            DropTargetMarker? target = markers.SingleOrDefault(candidate =>
                AutomationProperties.GetAutomationId(candidate) ==
                "Editor.Sequence.Block.depth_5.Body.0");
            True(target is not null,
                "Deepest child marker was not realized. Markers: " +
                string.Join(", ", markers.Select(candidate =>
                    AutomationProperties.GetAutomationId(candidate))));
            True(double.IsFinite(target!.ActualWidth) && target.ActualWidth > 0 &&
                 double.IsFinite(target.ActualHeight) && target.ActualHeight > 0,
                "The deepest realized child marker must acquire a finite, nonzero laid-out rectangle.");
            Equal(4d, target.Height);
            window.Close();
        });
        return Task.CompletedTask;
    }

    private static void Layout(FrameworkElement root)
    {
        root.Measure(new WpfSize(1180, 760));
        root.Arrange(new WpfRect(0, 0, 1180, 760));
        root.UpdateLayout();
    }

    private static void DrainDispatcher(Dispatcher dispatcher)
    {
        DispatcherFrame frame = new();
        dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
            new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }
}
