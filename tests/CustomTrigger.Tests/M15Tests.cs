using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using CustomTrigger.Editing;
using CustomTrigger.Execution;
using CustomTrigger.Models;
using CustomTrigger.Services;
using CustomTrigger.Triggers;
using CustomTrigger.UI;
using WpfApplication = System.Windows.Application;
using WpfSize = System.Windows.Size;
using WpfRect = System.Windows.Rect;

namespace CustomTrigger.Tests;

internal static partial class Program
{
    private static Task TestM15TokensAndLayoutAsync()
    {
        string root = FindProjectRoot();
        string tokens = File.ReadAllText(Path.Combine(root, "src", "CustomTrigger", "Themes",
            "SemanticTokens.xaml"));
        string editorXaml = File.ReadAllText(Path.Combine(root, "src", "CustomTrigger",
            "RuleEditorWindow.xaml"));
        string mainXaml = File.ReadAllText(Path.Combine(root, "src", "CustomTrigger",
            "MainWindow.xaml"));

        Equal(40d, M15DesignSystem.BlockRowHeight);
        Equal(6d, M15DesignSystem.BlockGap);
        Equal(20d, M15DesignSystem.ChipHeight);
        Equal(32d, M15DesignSystem.FieldHeight);
        Equal(16d, M15DesignSystem.IndentStep);
        Equal(560d, M15DesignSystem.PanelWidth);
        Equal(920d, M15DesignSystem.EditorContentMaxWidth);
        Equal(542d, M15DesignSystem.TenBlockContentHeight);
        Equal(632d, M15DesignSystem.EditorAvailableContentHeight);
        True(M15DesignSystem.TenBlockContentHeight <=
             M15DesignSystem.EditorAvailableContentHeight,
            "Ten collapsed blocks and the add row must fit the 1180x760 editor.");

        foreach (string token in new[]
                 {
                     "#FFF4F5F8", "#FFFFFFFF", "#FFE6E9EF", "#FFEEF0F5", "#FF1B2230",
                     "#FF5B6475", "#FF68707E", "#FF2563EB", "#FF0F7A52", "#FFB45309",
                     "#FFC03030", "#FF6D4AD8"
                 })
        {
            True(tokens.Contains(token, StringComparison.Ordinal),
                $"Missing frozen color token {token}.");
        }
        foreach (string token in new[]
                 {
                     "TypeH1\">28", "TypeH2\">22", "TypeBody\">14", "TypeSecondary\">13",
                     "TypeCaption\">12", "BlockRowHeight\">40", "BlockColumnGap\">6",
                     "ChipHeight\">20", "FieldHeight\">32", "IndentStep\">16",
                     "PanelWidth\">560", "EditorContentMaxWidth\">920",
                     "RadiusBlock\">10", "RadiusCard\">14", "RadiusPanel\">16"
                 })
        {
            True(tokens.Contains(token, StringComparison.Ordinal),
                $"Missing semantic token marker {token}.");
        }

        True(editorXaml.Contains("Width=\"1180\"", StringComparison.Ordinal) &&
             editorXaml.Contains("Height=\"760\"", StringComparison.Ordinal) &&
             editorXaml.Contains("MinWidth=\"900\"", StringComparison.Ordinal) &&
             editorXaml.Contains("MinHeight=\"600\"", StringComparison.Ordinal),
            "Editor window dimensions do not match the frozen M1.5 layout.");
        True(editorXaml.Contains("MaxWidth=\"{StaticResource EditorContentMaxWidth}\"",
                StringComparison.Ordinal) &&
             !editorXaml.Contains("積木庫", StringComparison.Ordinal) &&
             !editorXaml.Contains("Width=\"280\"", StringComparison.Ordinal),
            "Editor must have one centered canvas and no permanent palette.");
        True(mainXaml.Contains("Width=\"1180\"", StringComparison.Ordinal) &&
             mainXaml.Contains("MinWidth=\"900\"", StringComparison.Ordinal) &&
             !mainXaml.Contains("TemplatePanel", StringComparison.Ordinal),
            "Main screen must be responsive and contain no template-card area.");

        Rule hundred = RuleWith();
        BlockEditorModel model = new(hundred);
        for (int index = 0; index < 100; index++)
        {
            True(model.InsertFromPalette(RuleTypes.Wait), $"Block {index + 1} should insert.");
        }
        Equal(100, model.BlockCount);
        True(!model.InsertFromPalette(RuleTypes.Wait), "The 101st block must be rejected.");
        return Task.CompletedTask;
    }

    private static Task TestM15CollapseAsync()
    {
        Rule rule = RuleWith(
            Block("a", RuleTypes.Notify),
            Block("b", RuleTypes.Wait),
            Block("c", RuleTypes.Notify),
            Block("d", RuleTypes.Notify),
            Block("e", RuleTypes.Notify));
        BlockEditorModel model = new(rule);
        True(rule.Blocks.All(block => !model.IsExpanded(block.Id)),
            "Existing blocks must start collapsed.");

        model.SetExpanded("b", true);
        True(model.IsExpanded("b"), "Enter/title expansion state should be retained in memory.");
        model.SetExpanded("b", false);
        True(!model.IsExpanded("b"), "A second toggle must collapse the block.");
        string json = JsonSerializer.Serialize(rule, Infrastructure.JsonDefaults.Options);
        True(!json.Contains("expanded", StringComparison.OrdinalIgnoreCase),
            "Expansion state must never be written to rules.json.");

        BlockEditorModel reopened = new(rule.Clone());
        True(rule.Blocks.All(block => !reopened.IsExpanded(block.Id)),
            "Reopening a rule must collapse every block.");

        Rule containerRule = RuleWith(Block("repeat", RuleTypes.Repeat));
        containerRule.Blocks[0].Body =
        [
            Block("child-1", RuleTypes.Notify),
            Block("child-2", RuleTypes.Wait)
        ];
        BlockEditorModel container = new(containerRule);
        container.SetExpanded("repeat", true);
        True(container.IsExpanded("repeat") &&
             !container.IsExpanded("child-1") &&
             !container.IsExpanded("child-2"),
            "Expanded containers must keep their children collapsed.");
        container.SetExpanded("repeat", false);
        True(!container.IsExpanded("repeat"),
            "A container title toggle must hide the whole child sequence.");
        return Task.CompletedTask;
    }

    private static Task TestM15InsertionAsync()
    {
        Rule rule = RuleWith(
            Block("a", RuleTypes.Notify),
            Block("b", RuleTypes.Notify),
            Block("c", RuleTypes.Notify));
        BlockEditorModel model = new(rule);
        BlockDropTarget afterB = InsertionDescription.After(rule, rule.Blocks[1]);
        Equal(2, afterB.Index);
        Equal("插入到第 2 塊之後", InsertionDescription.For(rule, afterB));
        True(model.InsertFromPalette(RuleTypes.Wait, afterB), "Wait should insert after B.");
        Equal("a,b,wait,c", string.Join(",",
            rule.Blocks.Select(block => block.Id == model.SelectedBlockId ? "wait" : block.Id)));
        True(model.IsExpanded(model.SelectedBlockId!),
            "A newly inserted block must be expanded once.");

        Rule triggerFirst = RuleWith(Block("a", RuleTypes.Notify));
        BlockEditorModel triggerModel = new(triggerFirst);
        BlockDropTarget triggerTarget =
            new(new BlockSequenceAddress(null, BlockSequenceKind.Root), 0);
        Equal("插入到最前面", InsertionDescription.For(triggerFirst, triggerTarget));
        True(triggerModel.InsertFromPalette(RuleTypes.Notify, triggerTarget),
            "The trigger-row plus must insert as JSON block one.");
        Equal(RuleTypes.Notify, triggerFirst.Blocks[0].Type);
        Equal("a", triggerFirst.Blocks[1].Id);

        Rule nested = RuleWith(Block("repeat", RuleTypes.Repeat));
        nested.Blocks[0].Body =
        [
            Block("first", RuleTypes.Notify),
            Block("second", RuleTypes.Wait)
        ];
        BlockDropTarget branchEnd =
            new(new BlockSequenceAddress("repeat", BlockSequenceKind.Body), 2);
        Equal("插入到「重複 3 次」內，最後",
            InsertionDescription.For(nested, branchEnd));
        BlockEditorModel nestedModel = new(nested);
        True(nestedModel.InsertFromPalette(RuleTypes.Notify, branchEnd),
            "The branch add row should insert at the body tail.");
        Equal(3, nested.Blocks[0].Body.Count);
        Equal(16d, M15DesignSystem.IndentStep);

        string editorSource = File.ReadAllText(Path.Combine(FindProjectRoot(), "src",
            "CustomTrigger", "RuleEditorWindow.xaml.cs"));
        True(editorSource.Contains("Key.F && control", StringComparison.Ordinal) &&
             editorSource.Contains("InsertionDescription.After", StringComparison.Ordinal) &&
             editorSource.Contains("ActivatePanelSelection", StringComparison.Ordinal),
            "Keyboard insertion through Ctrl+F and Enter must remain wired.");
        True(editorSource.Contains("ClosePlusPanel();", StringComparison.Ordinal) &&
             editorSource.Contains("Ctrl+Z 可復原", StringComparison.Ordinal),
            "Insertion must close the panel and report undo availability.");
        return Task.CompletedTask;
    }

    private static Task TestM15PlusPanelAsync()
    {
        Equal("等待", BlockCatalog.Search("wait", BlockCatalog.ControlCategory).Single().Name);
        Equal(RuleTypes.Notify,
            BlockCatalog.Search("notify", BlockCatalog.ActionCategory).Single().Type);
        True(BlockCatalog.Search("資料夾", BlockCatalog.ActionCategory)
            .Any(item => item.Type == RuleTypes.OpenFolder),
            "Chinese block search must work.");
        True(!BlockCatalog.Search("script", BlockCatalog.ActionCategory).Any() &&
             BlockCatalog.Search("script", BlockCatalog.ScriptCategory).Single().IsAvailable,
            "Script lives in its own category and is available behind the setting.");
        True(M15DesignSystem.IsUnavailableMilestoneQuery("腳本") &&
             M15DesignSystem.IsUnavailableMilestoneQuery("data"),
            "Unreleased milestones need a dedicated empty-result message.");
        Equal(5, TemplateFactory.All.Count);

        string xaml = File.ReadAllText(Path.Combine(FindProjectRoot(), "src", "CustomTrigger",
            "RuleEditorWindow.xaml"));
        string source = File.ReadAllText(Path.Combine(FindProjectRoot(), "src", "CustomTrigger",
            "RuleEditorWindow.xaml.cs"));
        True(xaml.Contains("<TabControl x:Name=\"PanelTabs\"", StringComparison.Ordinal) &&
             xaml.Contains("Header=\"觸發器\"", StringComparison.Ordinal) &&
             xaml.Contains("Header=\"積木\"", StringComparison.Ordinal) &&
             xaml.Contains("Header=\"範本\"", StringComparison.Ordinal),
            "The add panel must expose trigger, block, and template tabs.");
        True(xaml.Contains("KeyboardNavigation.TabNavigation=\"Cycle\"", StringComparison.Ordinal) &&
             xaml.Contains("AutomationProperties.Name=\"新增積木\"", StringComparison.Ordinal) &&
             xaml.Contains("Background=\"#570F172A\"", StringComparison.Ordinal),
            "The add panel must be focus-trapped and named for UIA.");
        True(source.Contains("Style = (Style)FindResource(\"ChipButton\")",
                StringComparison.Ordinal) &&
             source.Contains("FindVisualChild<TextBox>(TriggerParamsContentPanel)?.Focus()",
                StringComparison.Ordinal) &&
             !source.Contains("Content = \"參數\"", StringComparison.Ordinal),
            "The visible trigger chip alone must toggle params and focus their first field.");
        True(source.Contains("範本只能套用在空白捷徑", StringComparison.Ordinal) &&
             source.Contains("資料積木（M3）與腳本積木（M4）尚未推出", StringComparison.Ordinal) &&
             source.Contains("可試：通知、資料夾、等待、重複", StringComparison.Ordinal),
            "Template gating and unavailable/empty result guidance are missing.");
        True(source.Contains("preserveParametersForSameType", StringComparison.Ordinal) &&
             source.Contains("_model.Rule.Trigger.Params = NewTriggerParams(type)",
                 StringComparison.Ordinal),
            "Trigger changes must preserve same-type params and clear different-type params.");
        return Task.CompletedTask;
    }

    private static Task TestM15AccessibilityAsync()
    {
        StepDefinition notify = Block("notify", RuleTypes.Notify);
        Equal("通知，第 2 塊，收合",
            M15DesignSystem.BlockAutomationName(notify, 1, 0, expanded: false));
        Equal("通知，第 2 塊，展開",
            M15DesignSystem.BlockAutomationName(notify, 1, 0, expanded: true));

        StepDefinition repeat = Block("repeat", RuleTypes.Repeat);
        repeat.Body.Add(Block("child-1", RuleTypes.Notify));
        repeat.Body.Add(Block("child-2", RuleTypes.Wait));
        Equal("重複，第 1 塊，內含 2 塊，收合",
            M15DesignSystem.BlockAutomationName(repeat, 0, 0, expanded: false));

        BlockCatalogItem notifyItem = BlockCatalog.Find(RuleTypes.Notify)!;
        Equal("通知，動作", M15DesignSystem.PlusItemAutomationName(notifyItem));
        Equal(3, M15DesignSystem.RuleColumnCount(1180));
        Equal(2, M15DesignSystem.RuleColumnCount(944));
        Equal(2, M15DesignSystem.RuleColumnCount(820));

        string xaml = File.ReadAllText(Path.Combine(FindProjectRoot(), "src", "CustomTrigger",
            "RuleEditorWindow.xaml"));
        string source = File.ReadAllText(Path.Combine(FindProjectRoot(), "src", "CustomTrigger",
            "RuleEditorWindow.xaml.cs"));
        True(source.Contains("AutomationProperties.SetName(card", StringComparison.Ordinal) &&
             source.Contains("M15DesignSystem.BlockAutomationName", StringComparison.Ordinal) &&
             source.Contains("AutomationProperties.SetAutomationId(plus", StringComparison.Ordinal),
            "Block UIA names or automation IDs are missing.");
        True(xaml.Contains("AutomationProperties.AutomationId=\"Editor.Save\"", StringComparison.Ordinal) &&
             xaml.Contains("AutomationProperties.AutomationId=\"PlusPanel.Search\"",
                 StringComparison.Ordinal),
            "Stable automation IDs are missing from editor controls.");
        True(source.Contains("Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>",
                StringComparison.Ordinal) &&
             source.Contains("focus.Focus();", StringComparison.Ordinal),
            "Panel close must schedule focus return to its source control.");
        return Task.CompletedTask;
    }

    private static Task TestM15A31Async()
    {
        string root = FindProjectRoot();
        string xaml = File.ReadAllText(Path.Combine(root, "src", "CustomTrigger",
            "RuleEditorWindow.xaml"));
        string source = File.ReadAllText(Path.Combine(root, "src", "CustomTrigger",
            "RuleEditorWindow.xaml.cs"));

        True(xaml.Contains("Background=\"#570F172A\"", StringComparison.Ordinal),
            "The panel scrim must use the approved rgba(15,23,42,0.34) mockup value.");
        True(xaml.Contains("Padding=\"12\" Margin=\"0,4,0,0\"", StringComparison.Ordinal) &&
             xaml.Contains("AutomationProperties.Name=\"觸發器參數面板\"",
                 StringComparison.Ordinal),
            "Trigger parameters must use 12px padding and 4px spacing in one named panel.");
        True(source.Contains("TriggerRow.MinHeight = M15DesignSystem.BlockRowHeight",
                StringComparison.Ordinal) &&
             source.Contains("TriggerRow.MaxHeight = M15DesignSystem.BlockRowMaxHeight",
                StringComparison.Ordinal) &&
             source.Contains("TriggerRow.Height = M15DesignSystem.BlockRowHeight",
                 StringComparison.Ordinal),
            "A trigger row must remain adaptive at 40/64px while its chip toggles parameters.");
        True(source.Contains("Style = (Style)FindResource(\"ChipButton\")",
                StringComparison.Ordinal) &&
             source.Contains("_triggerChipButtons.Add(chip)", StringComparison.Ordinal) &&
             source.Contains("SetTriggerParametersVisible(!_showTriggerParameters",
                 StringComparison.Ordinal) &&
             !source.Contains("Content = \"參數\"", StringComparison.Ordinal),
            "Every visible parameter chip must open the same panel without an extra button.");
        True(source.Contains("FindVisualChild<TextBox>(TriggerParamsContentPanel)?.Focus()",
                StringComparison.Ordinal),
            "Opening trigger parameters must focus the first field in implementation.");
        True(source.Contains("AutomationProperties.SetName(chip", StringComparison.Ordinal) &&
             source.Contains("(_showTriggerParameters ? \"展開\" : \"收合\")",
                 StringComparison.Ordinal) &&
             source.Contains("AutomationProperties.SetAutomationId(chip",
                 StringComparison.Ordinal),
            "Trigger parameter chips need stateful UIA names and stable automation IDs.");
        True(source.Contains("if (_showTriggerParameters && TriggerParamsPanel.IsKeyboardFocusWithin)",
                StringComparison.Ordinal) &&
             source.Contains("SetTriggerParametersVisible(false, _activeTriggerChipIndex)",
                 StringComparison.Ordinal) &&
             source.Contains("FocusTriggerChip(chipIndex)",
                 StringComparison.Ordinal),
            "Esc from trigger fields must collapse the panel and return focus to its chip.");
        return Task.CompletedTask;
    }

    private static Task TestM15HistoryAsync()
    {
        DateTimeOffset now = new(DateTime.Today.AddHours(12));
        RunRecord success = HistoryRecord(RunResults.Ok, now.AddHours(-1), 10, 20);
        RunRecord failure = HistoryRecord(RunResults.Failed, now.AddHours(-2), 5);
        RunRecord waiting = HistoryRecord(RunResults.Missed, now.AddHours(-3));
        RunRecord old = HistoryRecord(RunResults.Ok, now.AddDays(-10), 1);
        List<RunRecord> records = [success, failure, waiting, old];

        Equal(1, HistoryViewLogic.Filter(records, HistoryFilter.Success, 7, null, now).Count);
        Equal(1, HistoryViewLogic.Filter(records, HistoryFilter.Failure, 7, null, now).Count);
        Equal(1, HistoryViewLogic.Filter(records, HistoryFilter.Waiting, 7, null, now).Count);
        Equal(4, HistoryViewLogic.Filter(records, HistoryFilter.All, null, null, now).Count);
        Equal(30, HistoryViewLogic.TotalDurationMs(success));
        Equal(("成功", "SuccessBrush", "SuccessTintBrush"),
            HistoryViewLogic.Status(success));
        Equal(("失敗", "DangerBrush", "DangerTintBrush"),
            HistoryViewLogic.Status(failure));
        Equal(("等待中", "WarningBrush", "WarningTintBrush"),
            HistoryViewLogic.Status(waiting));

        (int today, int todaySuccess, int todayFailure) =
            HistoryViewLogic.TodaySummary(records, now);
        Equal(3, today);
        Equal(1, todaySuccess);
        Equal(1, todayFailure);
        Equal(64d, M15DesignSystem.HistoryRowHeight);
        Equal(36d, M15DesignSystem.HistoryStepHeight);

        string source = File.ReadAllText(Path.Combine(FindProjectRoot(), "src", "CustomTrigger",
            "HistoryWindow.xaml.cs"));
        string xaml = File.ReadAllText(Path.Combine(FindProjectRoot(), "src", "CustomTrigger",
            "HistoryWindow.xaml"));
        True(source.Contains("Height = M15DesignSystem.HistoryRowHeight", StringComparison.Ordinal) &&
             source.Contains("Height = M15DesignSystem.HistoryStepHeight", StringComparison.Ordinal),
            "History rows and steps must use the frozen dimensions.");
        True(xaml.Contains("Content=\"全部\"", StringComparison.Ordinal) &&
             xaml.Contains("Content=\"成功\"", StringComparison.Ordinal) &&
             xaml.Contains("Content=\"失敗\"", StringComparison.Ordinal) &&
             xaml.Contains("Content=\"等待中\"", StringComparison.Ordinal),
            "History filter segments are incomplete.");
        return Task.CompletedTask;
    }

    private static Task TestM15HeadlessWindowConstructionAsync()
    {
        RunOnSta(() =>
        {
            using TestArea area = new("m15-headless-windows");
            RuleRepository repository = new(area.Paths);
            RuleLoadResult loaded = repository.Load();
            RuleExecutionService execution = NewExecution(area, ImmediateRunner());
            TrayIconService tray = new();
            TriggerRouter router = new(() => loaded.Document.Rules, execution);
            TriggerCoordinator triggers = new(() => loaded.Document.Rules, router, execution,
                area.LogStore);
            using AppController controller = new(area.Paths, loaded.Document, area.Settings,
                repository, new SettingsRepository(area.Paths), execution, triggers, tray);
            controller.ReplaceLogStore(area.LogStore);

            if (WpfApplication.Current is null)
            {
                App application = new();
                application.InitializeComponent();
            }

            MainWindow main = new(controller);
            RuleEditorWindow editor = new(controller, TemplateFactory.NewBlankRule());
            Rule hundredBlockRule = TemplateFactory.NewBlankRule();
            hundredBlockRule.Trigger.Type = RuleTypes.Usb;
            for (int index = 0; index < BlockEditorModel.MaximumBlocks; index++)
            {
                hundredBlockRule.Blocks.Add(new StepDefinition
                {
                    Id = $"hundred_{index + 1}",
                    Type = RuleTypes.Wait,
                    Params = new System.Text.Json.Nodes.JsonObject { ["seconds"] = 1 }
                });
            }
            RuleEditorWindow hundredBlockEditor = new(controller, hundredBlockRule);
            HistoryWindow history = new(controller);

            True(!editor.IsBottomAddRowEnabled && !editor.IsBottomAddRowFocusable &&
                 editor.IsBlankCanvasHintVisible &&
                 editor.BottomAddAutomationName.Contains("先選擇觸發器",
                     StringComparison.Ordinal) &&
                 editor.BottomAddHelpText.Contains("目前沒有觸發器",
                     StringComparison.Ordinal),
                "A04 disabled add row must stay visible, unfocusable, explained, and paired with the persistent hint.");

            editor.SelectTriggerForSmoke(RuleTypes.Usb);

            ((FrameworkElement)main.Content).Measure(new WpfSize(1180, 760));
            ((FrameworkElement)main.Content).Arrange(new WpfRect(0, 0, 1180, 760));
            ((FrameworkElement)editor.Content).Measure(new WpfSize(1180, 760));
            ((FrameworkElement)editor.Content).Arrange(new WpfRect(0, 0, 1180, 760));
            ((FrameworkElement)hundredBlockEditor.Content).Measure(new WpfSize(1180, 760));
            ((FrameworkElement)hundredBlockEditor.Content).Arrange(new WpfRect(0, 0, 1180, 760));
            ((FrameworkElement)history.Content).Measure(new WpfSize(1024, 720));
            ((FrameworkElement)history.Content).Arrange(new WpfRect(0, 0, 1024, 720));

            True(main.IsFunctionalEmptyState,
                "Headless main-window construction must retain empty state.");
            True(editor.HasSelectedTrigger && editor.IsBottomAddRowEnabled && editor.IsSaveEnabled,
                "Headless editor construction must wire trigger-dependent controls.");
            True(history.Content is not null,
                "Headless history construction must load its root visual.");
            True(hundredBlockEditor.RenderedBlockCount == BlockEditorModel.MaximumBlocks,
                "The editor must realize all 100 blocks for UIA and keyboard reachability.");
            tray.Dispose();
        });
        return Task.CompletedTask;
    }

    private static RunRecord HistoryRecord(string result, DateTimeOffset timestamp,
        params long[] durations) => new()
    {
        Ts = timestamp,
        RunId = $"run_{Guid.NewGuid():N}",
        RuleId = "r_history",
        RuleName = "History test",
        Trigger = RuleTypes.Usb,
        Source = "manual",
        Result = result,
        CompletedSteps = durations.Length,
        TotalSteps = durations.Length,
        Steps = durations.Select((duration, index) => new StepRunRecord
        {
            Id = $"s{index}",
            Type = RuleTypes.Notify,
            Result = result == RunResults.Failed ? StepResults.Failed : StepResults.Ok,
            DurationMs = duration,
            Summary = "test"
        }).ToList()
    };
}
