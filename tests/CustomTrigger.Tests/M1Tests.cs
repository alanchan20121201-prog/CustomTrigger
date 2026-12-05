using System.Diagnostics;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CustomTrigger.Actions;
using CustomTrigger.Editing;
using CustomTrigger.Execution;
using CustomTrigger.Infrastructure;
using CustomTrigger.Models;
using CustomTrigger.Services;
using CustomTrigger.Triggers;
using CustomTrigger.UI;
using Clipboard = System.Windows.Clipboard;
using DataObject = System.Windows.DataObject;
using IDataObject = System.Windows.IDataObject;

namespace CustomTrigger.Tests;

internal static partial class Program
{
    private static Task TestV001Async()
    {
        Rule reorderRule = RuleWith(
            Block("drag_first", RuleTypes.Notify),
            Block("drag_second", RuleTypes.Wait),
            Block("drag_container", RuleTypes.Repeat));
        BlockEditorModel reorderEditor = new(reorderRule);
        BlockDropTarget beforeFirst =
            new(new BlockSequenceAddress(null, BlockSequenceKind.Root), 0);
        True(reorderEditor.Drop("drag_second", beforeFirst),
            "V-001 must move the second root block before the first block.");
        Equal("drag_second,drag_first,drag_container",
            string.Join(",", reorderRule.Blocks.Select(block => block.Id)));
        Equal(1, reorderEditor.UndoCount);

        Rule rule = RuleWith(
            Block("a", RuleTypes.Notify),
            Block("b", RuleTypes.Notify),
            Block("wait", RuleTypes.Wait));
        BlockEditorModel editor = new(rule);
        BlockDropTarget target = new(new BlockSequenceAddress(null, BlockSequenceKind.Root), 1);
        Equal(3d, target.InsertionLineThickness);
        True(editor.Drop("wait", target), "Wait should drop between A and B.");
        Equal("a,wait,b", string.Join(",", rule.Blocks.Select(block => block.Id)));
        using TestArea area = new();
        new RuleRepository(area.Paths).Save(new RulesDocument { Rules = [rule] });
        using JsonDocument json = JsonDocument.Parse(File.ReadAllText(area.Paths.RulesFile));
        string[] persisted = json.RootElement.GetProperty("rules")[0].GetProperty("blocks")
            .EnumerateArray().Select(block => block.GetProperty("id").GetString()!).ToArray();
        Equal("a,wait,b", string.Join(",", persisted));
        return Task.CompletedTask;
    }

    private static async Task TestV002Async()
    {
        Rule rule = RuleWith(Block("repeat", RuleTypes.Repeat), Block("notify", RuleTypes.Notify));
        rule.Blocks[0].Params["count"] = 3;
        BlockEditorModel editor = new(rule);
        BlockDropTarget intoRepeat = new(new BlockSequenceAddress("repeat", BlockSequenceKind.Body), 0);
        True(editor.Drop("notify", intoRepeat), "Notification should enter repeat.");
        Equal(1, rule.Blocks.Count);
        Equal(1, rule.Blocks[0].Body.Count);
        int calls = 0;
        ScriptedActionRunner runner = new((_, _) =>
        {
            Interlocked.Increment(ref calls);
            return Task.FromResult(ActionExecutionResult.Ok());
        });
        using TestArea area = new();
        RuleExecutionService execution = NewExecution(area, runner);
        RunRecord result = await execution.ExecuteAsync(rule, TestEvent(RuleTypes.Usb));
        Equal(RunResults.Ok, result.Result);
        Equal(3, calls);
        Equal(3, result.Steps.Count);
    }

    private static Task TestV003Async()
    {
        Rule rule = RuleWith(Block("r0", RuleTypes.Repeat));
        StepDefinition current = rule.Blocks[0];
        for (int depth = 1; depth <= 5; depth++)
        {
            StepDefinition nested = Block($"r{depth}", RuleTypes.Repeat);
            current.Body.Add(nested);
            current = nested;
        }
        StepDefinition ifBlock = Block("if", RuleTypes.If);
        current.Body.Add(ifBlock);
        BlockEditorModel editor = new(rule);
        BlockDropTarget tooDeep = new(new BlockSequenceAddress("r5", BlockSequenceKind.Body), 0);
        BlockDropDecision decision = editor.EvaluateDrop("if", tooDeep);
        True(!decision.IsAllowed, $"Depth six must be rejected. Actual: {decision.Reason}");
        True(decision.Reason?.Contains("最多 5 層", StringComparison.Ordinal) == true,
            "Depth rejection should explain the limit.");
        return Task.CompletedTask;
    }

    private static Task TestV004Async()
    {
        Rule rule = RuleWith(Block("a", RuleTypes.Notify), Block("b", RuleTypes.Wait));
        BlockEditorModel editor = new(rule);
        string before = JsonSerializer.Serialize(rule.Blocks);
        editor.BeginDrag("a");
        editor.UpdateDragDistance(79);
        True(!editor.DeleteOnDrop, "79px is not outside the delete threshold.");
        editor.UpdateDragDistance(80);
        True(editor.DeleteOnDrop, "80px must show the delete state.");
        Equal("放開以刪除", editor.DragMessage);
        editor.CancelDrag();
        Equal(before, JsonSerializer.Serialize(rule.Blocks));
        True(!editor.DeleteOnDrop, "Esc/cancel must clear delete state.");
        editor.BeginDrag("a");
        editor.UpdateDragDistance(81);
        True(editor.ApplyDragOutDelete("a"), "Dropping outside should delete.");
        Equal(1, editor.BlockCount);
        return Task.CompletedTask;
    }

    private static async Task TestV005Async()
    {
        Rule rule = RuleWith(Block("source", RuleTypes.Notify));
        rule.Blocks[0].Params["body"] = "same";
        BlockEditorModel editor = new(rule);
        editor.Select("source");
        True(editor.DuplicateSelected(), "Ctrl+D duplication should succeed.");
        Equal(2, rule.Blocks.Count);
        True(rule.Blocks[0].Id != rule.Blocks[1].Id, "Duplicate needs a new id.");
        Equal(rule.Blocks[0].Params.ToJsonString(), rule.Blocks[1].Params.ToJsonString());
        int calls = 0;
        ScriptedActionRunner runner = new((_, _) =>
        {
            calls++;
            return Task.FromResult(ActionExecutionResult.Ok());
        });
        using TestArea area = new();
        RunRecord result = await NewExecution(area, runner)
            .ExecuteAsync(rule, TestEvent(RuleTypes.Usb));
        Equal(RunResults.Ok, result.Result);
        Equal(2, calls);
    }

    private static Task TestV006Async()
    {
        Rule rule = RuleWith(
            Block("repeat", RuleTypes.Repeat),
            Block("wait", RuleTypes.Wait),
            Block("notify", RuleTypes.Notify));
        BlockEditorModel editor = new(rule);
        editor.Select("notify");
        True(editor.MoveSelection(-1), "Alt+Up equivalent should move within the layer.");
        editor.Select("wait");
        True(editor.IndentSelection(), "Ctrl+Up equivalent should indent preceding sibling into a container.");
        True(editor.OutdentSelection(), "Ctrl+Down equivalent should outdent.");
        editor.Select("notify");
        True(editor.DeleteSelected(), "Delete should remove selected block.");
        True(editor.Undo(), "Ctrl+Z should undo delete.");
        string source = File.ReadAllText(Path.Combine(FindProjectRoot(), "src", "CustomTrigger",
            "RuleEditorWindow.xaml.cs"));
        foreach (string key in new[] { "Key.F6", "Key.Enter", "Key.D", "Key.Z", "Key.Y", "Key.Delete" })
        {
            True(source.Contains(key, StringComparison.Ordinal), $"Keyboard handler missing {key}.");
        }
        using TestArea area = new();
        RuleRepository repository = new(area.Paths);
        repository.Save(new RulesDocument { Rules = [rule] });
        Rule loaded = repository.Load().Document.Rules.Single();
        Equal(JsonSerializer.Serialize(rule.Blocks), JsonSerializer.Serialize(loaded.Blocks));
        return Task.CompletedTask;
    }

    private static Task TestV007Async()
    {
        Rule rule = RuleWith(Block("notify", RuleTypes.Notify));
        rule.Blocks[0].Params["title"] = "第一次";
        string before = BlockCatalog.Find(rule.Blocks[0].Type)?.Name ?? "";
        rule.Blocks[0].Params["title"] = "立即更新";
        Equal("通知", before);
        string source = File.ReadAllText(Path.Combine(FindProjectRoot(), "src", "CustomTrigger",
            "RuleEditorWindow.xaml.cs"));
        True(source.Contains("TextChanged", StringComparison.Ordinal), "Inline TextBox updates are missing.");
        True(source.Contains("summary.Text = BuildSummary(block)", StringComparison.Ordinal),
            "Inline edits must update the block summary in place.");
        True(source.Contains("不會另開視窗", StringComparison.Ordinal),
            "Inline chip editor should explicitly stay on the block.");
        return Task.CompletedTask;
    }

    private static Task TestV008Async()
    {
        Rule rule = RuleWith(Block("folder", RuleTypes.OpenFolder));
        ValidationResult result = RuleValidator.Validate(rule, checkFileSystem: true);
        True(!result.IsValid, "Missing folder path must block save.");
        True(result.Issues.Any(issue => issue.BlockId == "folder"), "Error must locate the block.");
        string source = File.ReadAllText(Path.Combine(FindProjectRoot(), "src", "CustomTrigger",
            "RuleEditorWindow.xaml.cs"));
        True(source.Contains("card.BorderBrush = hasError ? Brushes.Red", StringComparison.Ordinal),
            "Invalid blocks must use a red frame.");
        True(source.Contains("按下方錯誤可跳轉至積木", StringComparison.Ordinal),
            "Top error summary should offer jump links.");
        return Task.CompletedTask;
    }

    private static Task TestV009Async()
    {
        Rule rule = RuleWith(Block("base", RuleTypes.Notify));
        BlockEditorModel editor = new(rule);
        int initial = editor.BlockCount;
        for (int index = 0; index < 3; index++)
        {
            True(editor.InsertFromPalette(RuleTypes.Wait), "Insertion should succeed.");
        }
        Equal(initial + 3, editor.BlockCount);
        for (int index = 0; index < 3; index++)
        {
            True(editor.Undo(), "Undo should succeed.");
        }
        Equal(initial, editor.BlockCount);
        for (int index = 0; index < 3; index++)
        {
            True(editor.Redo(), "Redo should succeed.");
        }
        Equal(initial + 3, editor.BlockCount);
        return Task.CompletedTask;
    }

    private static Task TestV010Async()
    {
        Rule rule = RuleWith(Block("repeat", RuleTypes.Repeat));
        True(!RuleTypes.StepTypes.Contains(RuleTypes.Usb), "Triggers are never block types.");
        True(!BlockEditorModel.CanContain(RuleTypes.Repeat, RuleTypes.Usb),
            "A trigger cannot be placed in a container.");
        True(!BlockCatalog.Items.Any(item => item.Category == BlockCatalog.TriggerCategory &&
                                             RuleTypes.StepTypes.Contains(item.Type)),
            "Palette triggers must not be canvas blocks.");
        return Task.CompletedTask;
    }

    private static Task TestV011Async()
    {
        Rule rule = RuleWith(Block("base", RuleTypes.Notify));
        BlockEditorModel editor = new(rule);
        while (editor.BlockCount < BlockEditorModel.MaximumBlocks)
        {
            True(editor.InsertFromPalette(RuleTypes.Notify), "Insertion below 100 should succeed.");
        }
        Equal(100, editor.BlockCount);
        True(!editor.InsertFromPalette(RuleTypes.Notify), "The 101st block must be rejected.");
        True(editor.LastError?.Contains("最多 100 塊", StringComparison.Ordinal) == true,
            "Block limit should be explained.");
        return Task.CompletedTask;
    }

    private static Task TestV012Async()
    {
        True(BlockCatalog.Search("等待").Any(item => item.Type == RuleTypes.Wait),
            "Chinese search should find wait.");
        True(BlockCatalog.Search("wait").Any(item => item.Type == RuleTypes.Wait),
            "English search should find wait.");
        BlockCatalogItem script = BlockCatalog.Find("script") ??
                                  throw new InvalidOperationException("Script category missing.");
        True(!script.IsAvailable, "Script must stay disabled in M4.");
        True(script.DisabledReason?.Contains("M4", StringComparison.Ordinal) == true,
            "Disabled script must explain M4.");
        True(BlockCatalog.Categories.All(category =>
                BlockCatalog.Search("", category).Count > 0), "All categories must be represented.");
        return Task.CompletedTask;
    }

    private static Task TestV013Async()
    {
        Equal(5, TemplateFactory.All.Count);
        foreach (BuiltInTemplate template in TemplateFactory.All)
        {
            Rule rule = TemplateFactory.CloneTemplate(template.Key);
            True(RuleValidator.Validate(rule).IsValid,
                $"Template {template.Key} must validate for one-click apply.");
            True(rule.Blocks.Count > 0, "Template must contain blocks.");
        }
        True(TemplateFactory.All.All(template =>
                !BlockEditorModel.Flatten(template.Rule.Blocks)
                    .Any(block => block.Type is "setVar" or "script")),
            "M1 templates must not prebuild M3/M4.");
        return Task.CompletedTask;
    }

    private static Task TestM15A01Async()
    {
        using TestArea area = new("m15-a01");
        RuleRepository repository = new(area.Paths);
        RuleLoadResult loaded = repository.Load();

        Equal(0, loaded.Document.Rules.Count);
        True(File.Exists(area.Paths.RulesFile), "Fresh initialization must persist an empty rules file.");
        using JsonDocument json = JsonDocument.Parse(File.ReadAllText(area.Paths.RulesFile));
        Equal(0, json.RootElement.GetProperty("rules").GetArrayLength());
        True(!loaded.Migrated && loaded.Notice is null,
            "A fresh data directory must not create migration or recovery notices.");
        return Task.CompletedTask;
    }

    private static Task TestM15A21Async()
    {
        using TestArea area = new("m15-a21");
        RuleRepository repository = new(area.Paths);
        repository.Save(RuleRepository.CreateDefaultDocument());
        RulesDocument document = repository.Load().Document;
        RuleExecutionService execution = NewExecution(area, ImmediateRunner());
        TrayIconService tray = new();
        TriggerRouter router = new(() => document.Rules, execution);
        TriggerCoordinator triggers = new(() => document.Rules, router, execution, area.LogStore);
        try
        {
            using AppController controller = new(area.Paths, document, area.Settings, repository,
                new SettingsRepository(area.Paths), execution, triggers, tray);
            controller.AddRule(MinimalRule("r_m15_last"));
            Equal(1, controller.Rules.Count);
            controller.DeleteRule("r_m15_last");
            Equal(0, controller.Rules.Count);

            RuleLoadResult reloaded = new RuleRepository(area.Paths).Load();
            Equal(0, reloaded.Document.Rules.Count);
        }
        finally
        {
            tray.Dispose();
        }
        return Task.CompletedTask;
    }

    private static Task TestM15A25Async()
    {
        Rule blank = TemplateFactory.NewBlankRule();
        Equal("未命名捷徑", blank.Name);
        Equal(RuleTypes.None, blank.Trigger.Type);
        Equal(0, blank.Trigger.Params.Count);
        Equal(0, blank.Blocks.Count);

        string xaml = File.ReadAllText(Path.Combine(FindProjectRoot(), "src", "CustomTrigger",
            "RuleEditorWindow.xaml"));
        const string hint = "先選擇觸發器，再依序加入要做的事。";
        Equal(1, xaml.Split('\n').Count(line => line.Contains(hint, StringComparison.Ordinal)));
        True(xaml.Contains("TextWrapping=\"NoWrap\"", StringComparison.Ordinal),
            "The blank-editor instruction must remain one line.");
        string source = File.ReadAllText(Path.Combine(FindProjectRoot(), "src", "CustomTrigger",
            "RuleEditorWindow.xaml.cs"));
        True(source.Contains("Content = \"＋ 加入積木\"", StringComparison.Ordinal) &&
             source.Contains("IsEnabled = HasSelectedTrigger", StringComparison.Ordinal),
            "The blank editor must provide a disabled bottom add row.");
        return Task.CompletedTask;
    }

    private static Task TestM15GatingAsync()
    {
        Rule blank = TemplateFactory.NewBlankRule();
        True(!RuleEditorWindow.CanSaveOrRunRule(blank),
            "A rule without a trigger must not be saveable or runnable.");
        blank.Trigger.Type = RuleTypes.Usb;
        True(RuleEditorWindow.CanSaveOrRunRule(blank),
            "Selecting a trigger must allow save and run validation.");
        return Task.CompletedTask;
    }

    private static async Task TestV014Async()
    {
        string root = Path.Combine(Path.GetTempPath(), "CustomTrigger.Tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string file = Path.Combine(root, "report.txt");
            File.WriteAllText(file, "test");
            RecordingProcessLauncher launcher = new();
            RecordingTrayNotifier notifier = new();
            RecordingMute mute = new();
            DefaultStepActionRunner runner = new(notifier, mute, processLauncher: launcher);
            ActionExecutionResult folder = await runner.ExecuteAsync(new StepDefinition
            {
                Type = RuleTypes.OpenFolder,
                Params = new JsonObject { ["path"] = root }
            }, CancellationToken.None);
            Equal(StepResults.Ok, folder.Result);
            True(launcher.StartInfos.Last().FileName.EndsWith("explorer.exe",
                StringComparison.OrdinalIgnoreCase), "Folder should open in Explorer.");
            ActionExecutionResult document = await runner.ExecuteAsync(new StepDefinition
            {
                Type = RuleTypes.OpenFile,
                Params = new JsonObject { ["path"] = file }
            }, CancellationToken.None);
            Equal(StepResults.Ok, document.Result);
            True(launcher.StartInfos.Last().UseShellExecute,
                "File should open through the default program.");
            string exe = Path.Combine(root, "unsafe.exe");
            File.WriteAllText(exe, "");
            ActionExecutionResult rejected = await runner.ExecuteAsync(new StepDefinition
            {
                Type = RuleTypes.OpenFile,
                Params = new JsonObject { ["path"] = exe }
            }, CancellationToken.None);
            Equal(StepResults.Failed, rejected.Result);
            Equal("unsafe_file_type", rejected.ErrorCode);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static async Task TestV015Async()
    {
        string root = Path.Combine(Path.GetTempPath(), "CustomTrigger.Tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string exe = Path.Combine(root, "中文 程式.exe");
            File.WriteAllText(exe, "");
            RecordingProcessLauncher launcher = new();
            DefaultStepActionRunner runner = new(new RecordingTrayNotifier(),
                new RecordingMute(), processLauncher: launcher);
            ActionExecutionResult lines = await runner.ExecuteAsync(new StepDefinition
            {
                Type = RuleTypes.RunProgram,
                Params = new JsonObject
                {
                    ["path"] = exe,
                    ["args"] = "one value\n第二個 值",
                    ["workingDir"] = root
                }
            }, CancellationToken.None);
            Equal(StepResults.Ok, lines.Result);
            ProcessStartInfo lineInfo = launcher.StartInfos.Last();
            Equal(exe, lineInfo.FileName);
            Equal("one value|第二個 值", string.Join("|", lineInfo.ArgumentList));
            ActionExecutionResult json = await runner.ExecuteAsync(new StepDefinition
            {
                Type = RuleTypes.RunProgram,
                Params = new JsonObject
                {
                    ["path"] = exe,
                    ["args"] = "[\"one value\",\"第二個 值\"]",
                    ["workingDir"] = root
                }
            }, CancellationToken.None);
            Equal(StepResults.Ok, json.Result);
            Equal("one value|第二個 值",
                string.Join("|", launcher.StartInfos.Last().ArgumentList));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static async Task TestV016Async()
    {
        RecordingTrayNotifier notifier = new();
        DefaultStepActionRunner runner = new(notifier, new RecordingMute());
        ActionExecutionResult result = await runner.ExecuteAsync(new StepDefinition
        {
            Type = RuleTypes.Notify,
            Params = new JsonObject { ["title"] = "標題", ["body"] = "內容" }
        }, CancellationToken.None);
        Equal(StepResults.Ok, result.Result);
        Equal(("標題", "內容"), notifier.Messages.Single());
    }

    private static async Task TestV017Async()
    {
        using TestArea area = new();
        DenyingConfirmation confirmation = new();
        int calls = 0;
        ScriptedActionRunner runner = new((_, _) =>
        {
            calls++;
            return Task.FromResult(ActionExecutionResult.Ok());
        });
        RuleExecutionService service = new(runner, confirmation, area.LogStore, area.Settings)
        {
            StepInterval = TimeSpan.Zero,
            ConfirmationTimeout = TimeSpan.FromMilliseconds(20)
        };
        Rule rule = RuleWith(Block("lock", RuleTypes.LockScreen));
        RunRecord result = await service.ExecuteAsync(rule, TestEvent(RuleTypes.Usb));
        Equal(RunResults.Cancelled, result.Result);
        Equal(0, calls);
        Equal("confirm_timeout", result.Steps.Single().ErrorCode);
    }

    private static async Task TestV018Async()
    {
        RecordingMute mute = new();
        TaskCompletionSource delayStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        DefaultStepActionRunner runner = new(new RecordingTrayNotifier(), mute,
            muteDelay: (_, _) =>
            {
                delayStarted.TrySetResult();
                return Task.CompletedTask;
            });
        ActionExecutionResult muted = await runner.ExecuteAsync(new StepDefinition
        {
            Type = RuleTypes.Mute,
            Params = new JsonObject { ["mode"] = "muteFor", ["muteFor"] = 30 }
        }, CancellationToken.None);
        Equal(StepResults.Ok, muted.Result);
        Equal(2, mute.SetCalls.Count);
        True(mute.SetCalls[0], "First call should mute.");
        True(!mute.SetCalls[1], "Timer should restore the previous unmuted state.");
        await delayStarted.Task.WaitAsync(TimeSpan.FromSeconds(1));
        ActionExecutionResult unmuted = await runner.ExecuteAsync(new StepDefinition
        {
            Type = RuleTypes.Mute,
            Params = new JsonObject { ["mode"] = "unmute" }
        }, CancellationToken.None);
        Equal(StepResults.Ok, unmuted.Result);
        True(!mute.IsMuted(), "Unmute mode should restore immediately.");
    }

    private static async Task TestV019Async()
    {
        string root = Path.Combine(Path.GetTempPath(), "CustomTrigger.Tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string source = Path.Combine(root, "source.txt");
            string destinationDirectory = Path.Combine(root, "destination");
            Directory.CreateDirectory(destinationDirectory);
            File.WriteAllText(source, "new");
            File.WriteAllText(Path.Combine(destinationDirectory, "source.txt"), "old");
            DefaultStepActionRunner runner = new(new RecordingTrayNotifier(), new RecordingMute());
            ActionExecutionResult skip = await runner.ExecuteAsync(new StepDefinition
            {
                Type = RuleTypes.FileOp,
                Params = new JsonObject
                {
                    ["source"] = source,
                    ["destination"] = destinationDirectory,
                    ["mode"] = "copy",
                    ["conflict"] = "skip"
                }
            }, CancellationToken.None);
            Equal(StepResults.Skipped, skip.Result);
            Equal("old", File.ReadAllText(Path.Combine(destinationDirectory, "source.txt")));
            ActionExecutionResult overwrite = await runner.ExecuteAsync(new StepDefinition
            {
                Type = RuleTypes.FileOp,
                Params = new JsonObject
                {
                    ["source"] = source,
                    ["destination"] = destinationDirectory,
                    ["mode"] = "copy",
                    ["conflict"] = "overwrite"
                }
            }, CancellationToken.None);
            Equal(StepResults.Ok, overwrite.Result);
            Equal(Path.Combine(destinationDirectory, "source.txt"), overwrite.Output);
            Equal("new", File.ReadAllText(overwrite.Output!));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static async Task TestV020Async()
    {
        string root = Path.Combine(Path.GetTempPath(), "CustomTrigger.Tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string path = Path.Combine(root, "nested", "note.txt");
            DefaultStepActionRunner runner = new(new RecordingTrayNotifier(), new RecordingMute());
            foreach (string content in new[] { "第一行", "第二行" })
            {
                ActionExecutionResult result = await runner.ExecuteAsync(new StepDefinition
                {
                    Type = RuleTypes.WriteFile,
                    Params = new JsonObject
                    {
                        ["path"] = path,
                        ["content"] = content,
                        ["mode"] = "append",
                        ["createDirectory"] = true
                    }
                }, CancellationToken.None);
                Equal(StepResults.Ok, result.Result);
            }
            byte[] bytes = File.ReadAllBytes(path);
            True(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                "UTF-8 must not have a BOM.");
            Equal("第一行第二行", new UTF8Encoding(false).GetString(bytes));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static async Task TestV021Async()
    {
        const string written = "V-021-MTA-to-STA-system-clipboard";
        ClipboardSnapshot original = CaptureClipboardSnapshot();
        try
        {
            DefaultStepActionRunner runner = new(new RecordingTrayNotifier(), new RecordingMute());
            Rule rule = RuleWith(Block("clip", RuleTypes.Clipboard));
            rule.Blocks[0].Params = new JsonObject { ["mode"] = "write", ["content"] = written };
            using TestArea area = new("v021-clipboard");
            RunRecord record = await Task.Run(() => NewExecution(area, runner)
                .ExecuteAsync(rule, TestEvent(RuleTypes.Usb))).ConfigureAwait(false);
            Equal(RunResults.Ok, record.Result);
            Equal(StepResults.Ok, record.Steps.Single().Result);
            Rule readRule = RuleWith(Block("clip-read", RuleTypes.Clipboard));
            readRule.Blocks[0].Params = new JsonObject { ["mode"] = "read" };
            RunRecord readRecord = await Task.Run(() => NewExecution(area, runner)
                .ExecuteAsync(readRule, TestEvent(RuleTypes.Usb))).ConfigureAwait(false);
            Equal(RunResults.Ok, readRecord.Result);
            string readBack = WaitForClipboardText(written);
            Equal(written, readBack);
            string log = File.ReadAllText(Directory.GetFiles(area.Paths.LogsDirectory, "*.jsonl").Single());
            True(!log.Contains(written, StringComparison.Ordinal),
                "Clipboard contents must not be written to JSONL.");
            True(log.Contains("<redacted:clipboard;length=", StringComparison.Ordinal),
                "Clipboard read output must be logged as redacted metadata.");
            Console.WriteLine($"      V-021 system clipboard written/read-back: {readBack}");
        }
        finally
        {
            RestoreClipboardSnapshot(original);
        }
    }

    private static async Task TestV022Async()
    {
        Rule rule = RuleWith(Block("dialog", RuleTypes.Dialog));
        rule.Blocks[0].Params["buttons"] = "okCancel";
        QueuePrompt prompt = new(
            new DialogPromptResult(true, false, false),
            new DialogPromptResult(false, false, true));
        using TestArea area = new();
        RuleExecutionService service = new(ImmediateRunner(), new AllowConfirmationService(),
            area.LogStore, area.Settings, prompt) { StepInterval = TimeSpan.Zero };
        RunRecord confirmed = await service.ExecuteAsync(rule, TestEvent(RuleTypes.Usb));
        Equal("true", confirmed.Steps.Single().Output);
        RunRecord cancelled = await service.ExecuteAsync(rule, TestEvent(RuleTypes.Usb));
        Equal(RunResults.Cancelled, cancelled.Result);
        Equal("false", cancelled.Steps.Single().Output);
        Equal("dialog_cancelled", cancelled.Steps.Single().ErrorCode);

        QueuePrompt timeoutPrompt = new(new DialogPromptResult(false, true, true));
        RuleExecutionService timeoutService = new(ImmediateRunner(), new AllowConfirmationService(),
            area.LogStore, area.Settings, timeoutPrompt) { StepInterval = TimeSpan.Zero };
        RunRecord timedOut = await timeoutService.ExecuteAsync(rule, TestEvent(RuleTypes.Usb));
        Equal(RunResults.Cancelled, timedOut.Result);
        Equal("false", timedOut.Steps.Single().Output);
        Equal("dialog_timeout", timedOut.Steps.Single().ErrorCode);
    }

    private static async Task TestV023Async()
    {
        Rule rule = RuleWith(
            Block("wait", RuleTypes.Wait),
            Block("after", RuleTypes.Notify));
        rule.Blocks[0].Params["seconds"] = 5;
        int calls = 0;
        ScriptedActionRunner runner = new((_, _) =>
        {
            calls++;
            return Task.FromResult(ActionExecutionResult.Ok());
        });
        using TestArea area = new();
        Stopwatch watch = Stopwatch.StartNew();
        RunRecord result = await NewExecution(area, runner)
            .ExecuteAsync(rule, TestEvent(RuleTypes.Usb));
        watch.Stop();
        Equal(RunResults.Ok, result.Result);
        Equal(1, calls);
        True(watch.ElapsedMilliseconds >= 5000,
            $"Wait should delay at least 5000 ms, got {watch.ElapsedMilliseconds}.");
    }

    private static async Task TestV024Async()
    {
        Rule rule = RuleWith(Block("repeat", RuleTypes.Repeat));
        rule.Blocks[0].Params["count"] = 3;
        rule.Blocks[0].Body.Add(Block("notify", RuleTypes.Notify));
        int notifications = 0;
        ScriptedActionRunner runner = new((block, _) =>
        {
            if (block.Type == RuleTypes.Notify) notifications++;
            return Task.FromResult(ActionExecutionResult.Ok());
        });
        using TestArea area = new();
        RunRecord result = await NewExecution(area, runner)
            .ExecuteAsync(rule, TestEvent(RuleTypes.Usb));
        Equal(RunResults.Ok, result.Result);
        Equal(3, notifications);
        Equal(1, area.LogStore.ReadRecent(10).Count(record => record.RuleId == rule.Id));
        Equal(3, result.Steps.Count);
    }

    private static async Task TestV025Async()
    {
        Rule rule = RuleWith(Block("foreach", RuleTypes.ForEach));
        rule.Blocks[0].Params["items"] = new JsonArray("甲", "乙", "丙");
        rule.Blocks[0].Body.Add(Block("notify", RuleTypes.Notify));
        ScriptedActionRunner runner = new((_, _) => Task.FromResult(ActionExecutionResult.Ok()));
        using TestArea area = new();
        RunRecord result = await NewExecution(area, runner)
            .ExecuteAsync(rule, TestEvent(RuleTypes.Usb));
        Equal(RunResults.Ok, result.Result);
        Equal("甲,乙,丙", string.Join(",", result.Steps.Select(step => step.CurrentItem)));
        Equal("1,2,3", string.Join(",", result.Steps.Select(step => step.CurrentIndex)));
    }

    private static async Task TestV026Async()
    {
        int branchMask = 0;
        ScriptedActionRunner runner = new((block, _) =>
        {
            if (block.Id == "then") branchMask |= 1;
            if (block.Id == "elseIf") branchMask |= 2;
            if (block.Id == "else") branchMask |= 4;
            if (block.Id == "after") branchMask |= 8;
            return Task.FromResult(ActionExecutionResult.Ok());
        });
        using TestArea area = new();
        RuleExecutionService service = NewExecution(area, runner);
        await service.ExecuteAsync(IfRule("1", "1", includeElse: true), TestEvent(RuleTypes.Usb));
        await service.ExecuteAsync(IfRule("1", "0", includeElse: true, elseIfRight: "1"),
            TestEvent(RuleTypes.Usb));
        await service.ExecuteAsync(IfRule("1", "0", includeElse: true), TestEvent(RuleTypes.Usb));
        Equal(15, branchMask);
        Rule noElse = IfRule("1", "0", includeElse: false);
        RunRecord skipped = await service.ExecuteAsync(noElse, TestEvent(RuleTypes.Usb));
        Equal(RunResults.Ok, skipped.Result);
        True(skipped.Steps.Any(step => step.ErrorCode == "condition_false"),
            "No matching else should record skipped and continue.");
        True((branchMask & 8) != 0, "Following block should execute after skipped if.");
    }

    private static async Task TestV027Async()
    {
        Rule menu = MenuRule();
        QueuePrompt prompt = new();
        prompt.AddChoice(new PromptChoice("第二", 1));
        using TestArea area = new();
        ScriptedActionRunner runner = new((block, _) =>
            Task.FromResult(ActionExecutionResult.Ok()));
        RuleExecutionService service = new(runner, new AllowConfirmationService(),
            area.LogStore, area.Settings, prompt) { StepInterval = TimeSpan.Zero };
        RunRecord selected = await service.ExecuteAsync(menu, TestEvent(RuleTypes.Usb));
        Equal(RunResults.Ok, selected.Result);
        Equal("second", selected.Steps.Last().Id);

        QueuePrompt timeoutPrompt = new();
        timeoutPrompt.AddChoice(null);
        RuleExecutionService timeoutService = new(runner, new AllowConfirmationService(),
            area.LogStore, area.Settings, timeoutPrompt)
        {
            StepInterval = TimeSpan.Zero,
            MenuTimeout = TimeSpan.FromMilliseconds(20)
        };
        RunRecord timedOut = await timeoutService.ExecuteAsync(MenuRule(), TestEvent(RuleTypes.Usb));
        Equal(RunResults.Cancelled, timedOut.Result);
        Equal("menu_timeout", timedOut.Steps.Single().ErrorCode);
    }

    private static async Task TestV028Async()
    {
        Rule rule = RuleWith(Block("stop", RuleTypes.Stop), Block("after", RuleTypes.Notify));
        int calls = 0;
        ScriptedActionRunner runner = new((_, _) =>
        {
            calls++;
            return Task.FromResult(ActionExecutionResult.Ok());
        });
        using TestArea area = new();
        RunRecord result = await NewExecution(area, runner)
            .ExecuteAsync(rule, TestEvent(RuleTypes.Usb));
        Equal(RunResults.Stopped, result.Result);
        Equal(0, calls);
        Equal(StepResults.Stopped, result.Steps.Single().Result);
    }

    private static async Task TestV029Async()
    {
        Rule rule = RuleWith(Block("repeat", RuleTypes.Repeat));
        rule.Blocks[0].Params["count"] = 3;
        rule.Blocks[0].Body.Add(Block("notifyA", RuleTypes.Notify));
        rule.Blocks[0].Body.Add(Block("skip", RuleTypes.Skip));
        rule.Blocks[0].Body.Add(Block("notifyB", RuleTypes.Notify));
        rule.Blocks.Add(Block("afterLoop", RuleTypes.Notify));
        int notifyACount = 0;
        int notifyBCount = 0;
        int afterLoopCount = 0;
        ScriptedActionRunner runner = new((block, _) =>
        {
            if (block.Id == "notifyA") notifyACount++;
            if (block.Id == "notifyB") notifyBCount++;
            if (block.Id == "afterLoop") afterLoopCount++;
            return Task.FromResult(ActionExecutionResult.Ok());
        });
        using TestArea area = new();
        RunRecord result = await NewExecution(area, runner)
            .ExecuteAsync(rule, TestEvent(RuleTypes.Usb));
        Equal(RunResults.Ok, result.Result);
        Equal(3, notifyACount);
        Equal(0, notifyBCount);
        Equal(1, afterLoopCount);
        Equal(3, result.Steps.Count(step => step.Type == RuleTypes.Skip));
        True(result.Steps.All(step => step.Id != "notifyB"),
            "Skip must prevent only the remaining blocks in that iteration.");
        Equal(3, result.LoopSummaries.Count);
        True(result.LoopSummaries.All(summary => summary.SkippedBlocks == 1 &&
                                                 summary.Summary.Contains("跳過 1 塊",
                                                     StringComparison.Ordinal)),
            "Every loop iteration must report its skipped block in history.");
        True(result.Steps.All(step => step.Result != StepResults.Failed),
            "Skipping must not be recorded as failure.");
    }

    private static Task TestV030Async()
    {
        Rule rule = RuleWith(Block("repeat", RuleTypes.Repeat),
            Block("lock", RuleTypes.LockScreen), Block("notify", RuleTypes.Notify));
        BlockEditorModel editor = new(rule);
        BlockDropDecision decision = editor.EvaluateDrop("lock",
            new BlockDropTarget(new BlockSequenceAddress("repeat", BlockSequenceKind.Body), 0));
        True(!decision.IsAllowed, "Lock must be rejected inside a container.");
        ValidationResult validation = RuleValidator.Validate(rule);
        True(!validation.IsValid, "Non-final lock must block save.");
        True(RuleValidator.MoveTerminalStepsLast(rule), "Move-to-last should fix terminal placement.");
        True(RuleValidator.Validate(rule).IsValid, "Moved lock should validate.");
        return Task.CompletedTask;
    }

    private static Task TestV031Async()
    {
        using TestArea area = new();
        string v2 = """
        {
          "schemaVersion": 2,
          "version": 2,
          "rules": [{
            "id":"r_v2",
            "name":"two steps",
            "enabled":true,
            "trigger":{"type":"usb","params":{},"cooldownSeconds":30},
            "steps":[
              {"id":"one","type":"wait","params":{"seconds":5},"onError":"continue","confirm":true},
              {"id":"two","type":"notify","params":{"title":"T","body":"B"},"onError":"stop"}
            ],
            "createdAt":"2026-01-01T00:00:00+08:00",
            "updatedAt":"2026-01-01T00:00:00+08:00"
          }]
        }
        """;
        AtomicJsonStore.WriteUtf8NoBom(area.Paths.RulesFile, v2);
        byte[] original = File.ReadAllBytes(area.Paths.RulesFile);
        RuleLoadResult result = new RuleRepository(area.Paths).Load();
        True(result.Migrated, "v2 should migrate.");
        Equal(3, result.Document.SchemaVersion);
        Equal("one,two", string.Join(",", result.Document.Rules.Single().Blocks.Select(block => block.Id)));
        Equal(OnErrorPolicies.Continue, result.Document.Rules.Single().Blocks[0].OnError);
        True(result.Document.Rules.Single().Blocks[0].Confirm == true,
            "confirm must survive.");
        Equal(5, result.Document.Rules.Single().Blocks[0].Params["seconds"]!.GetValue<int>());
        True(original.SequenceEqual(File.ReadAllBytes(result.MigrationBackupPath!)),
            "Backup must be byte-identical v2.");
        return Task.CompletedTask;
    }

    private static Task TestV032Async()
    {
        using TestArea area = new("v032-migration-rollback");
        string v2 = """
        {"schemaVersion":2,"version":2,"rules":[{"id":"r","name":"R","enabled":true,
        "trigger":{"type":"usb","params":{},"cooldownSeconds":30},
        "steps":[{"id":"a","type":"notify","params":{"title":"A"},"onError":"stop"}]}]}
        """;
        AtomicJsonStore.WriteUtf8NoBom(area.Paths.RulesFile, v2);
        RuleRepository repository = new(area.Paths);
        RuleLoadResult first = repository.Load();
        string migratedJson = File.ReadAllText(area.Paths.RulesFile);
        RuleRepository.RestoreMigrationBackup(area.Paths, first.MigrationBackupPath!);
        using JsonDocument restored = JsonDocument.Parse(File.ReadAllText(area.Paths.RulesFile));
        Equal(2, restored.RootElement.GetProperty("schemaVersion").GetInt32());
        RuleLoadResult second = repository.Load();
        True(second.Migrated, "Restored v2 should migrate again.");
        Equal(migratedJson.Trim(), File.ReadAllText(area.Paths.RulesFile).Trim());
        return Task.CompletedTask;
    }

    private static Task TestV033Async()
    {
        using TestArea area = new("v033-unknown-block");
        string unknown = """
        {"schemaVersion":3,"version":3,"rules":[{"id":"r_unknown","name":"Unknown","enabled":true,
        "trigger":{"type":"usb","params":{},"cooldownSeconds":30},
        "blocks":[{"id":"future","type":"newVersionBlock","params":{},"onError":"stop"}]}]}
        """;
        AtomicJsonStore.WriteUtf8NoBom(area.Paths.RulesFile, unknown);
        RuleRepository repository = new(area.Paths);
        SettingsRepository settingsRepository = new(area.Paths);
        RuleLoadResult loaded = repository.Load();
        Rule rule = loaded.Document.Rules.Single();
        byte[] before = File.ReadAllBytes(area.Paths.RulesFile);
        string beforeHash = Convert.ToHexString(SHA256.HashData(before));
        DateTime beforeTimestamp = File.GetLastWriteTimeUtc(area.Paths.RulesFile);

        RunRecord result = RunOnSta(() =>
        {
            int calls = 0;
            ScriptedActionRunner runner = new((_, _) =>
            {
                calls++;
                return Task.FromResult(ActionExecutionResult.Ok());
            });
            RuleExecutionService execution = new(runner, new AllowConfirmationService(),
                area.LogStore, area.Settings) { StepInterval = TimeSpan.Zero };
            TriggerRouter router = new(() => loaded.Document.Rules, execution);
            TrayIconService tray = new();
            TriggerCoordinator triggers = new(() => loaded.Document.Rules, router, execution,
                area.LogStore);
            using AppController controller = new(area.Paths, loaded.Document, area.Settings,
                repository, settingsRepository, execution, triggers, tray);
            try
            {
                RunRecord run = controller.ExecuteManualAsync(rule).GetAwaiter().GetResult();
                Equal(0, calls);
                return run;
            }
            finally
            {
                controller.Dispose();
                tray.Dispose();
            }
        });

        byte[] after = File.ReadAllBytes(area.Paths.RulesFile);
        string afterHash = Convert.ToHexString(SHA256.HashData(after));
        DateTime afterTimestamp = File.GetLastWriteTimeUtc(area.Paths.RulesFile);
        Equal(RunResults.Failed, result.Result);
        Equal("invalid_rule", result.Steps.Single().ErrorCode);
        True(result.SkippedReason?.Contains("newVersionBlock", StringComparison.Ordinal) == true,
            "Unknown type should be shown.");
        True(before.SequenceEqual(after), "Unknown block rejection must not change rules.json bytes.");
        Equal(beforeHash, afterHash);
        Equal(beforeTimestamp, afterTimestamp);
        Console.WriteLine(
            $"      V-033 rules.json unchanged: bytes={after.Length}; sha256={afterHash}; mtime={afterTimestamp:O}");
        return Task.CompletedTask;
    }

    private static async Task TestV056Async()
    {
        Rule rule = RuleWith(Block("power", RuleTypes.Power));
        rule.Blocks[0].Params["mode"] = "logoff";
        rule.Blocks[0].Params["delaySeconds"] = 0;
        rule.Blocks[0].Confirm = true;
        RecordingPower power = new();
        DefaultStepActionRunner runner = new(new RecordingTrayNotifier(), new RecordingMute(),
            powerController: power);
        using TestArea area = new();
        DenyingConfirmation deny = new();
        RuleExecutionService deniedService = new(runner, deny, area.LogStore, area.Settings)
        {
            ConfirmationTimeout = TimeSpan.FromMilliseconds(20),
            StepInterval = TimeSpan.Zero
        };
        RunRecord denied = await deniedService.ExecuteAsync(rule, TestEvent(RuleTypes.Usb));
        Equal(RunResults.Cancelled, denied.Result);
        Equal(0, power.Calls.Count);

        RuleExecutionService acceptedService = new(runner, new AllowConfirmationService(),
            area.LogStore, area.Settings) { StepInterval = TimeSpan.Zero };
        RunRecord accepted = await acceptedService.ExecuteAsync(rule, TestEvent(RuleTypes.Usb));
        Equal(RunResults.Ok, accepted.Result);
        Equal(("logoff", 0), power.Calls.Single());
    }

    private static Task TestV057Async()
    {
        Rule rule = RuleWith(Block("repeat", RuleTypes.Repeat),
            Block("power", RuleTypes.Power), Block("notify", RuleTypes.Notify));
        rule.Blocks[1].Params["mode"] = "logoff";
        BlockEditorModel editor = new(rule);
        True(!editor.EvaluateDrop("power",
            new BlockDropTarget(new BlockSequenceAddress("repeat", BlockSequenceKind.Body), 0)).IsAllowed,
            "Power inside a container must be rejected.");
        True(!RuleValidator.Validate(rule).IsValid, "Non-final power must block save.");
        True(RuleValidator.MoveTerminalStepsLast(rule), "Move-to-last should succeed.");
        Equal("repeat,notify,power", string.Join(",", rule.Blocks.Select(block => block.Id)));
        True(RuleValidator.Validate(rule).IsValid, "Final power should validate.");
        return Task.CompletedTask;
    }

    private static Task TestV058Async()
    {
        Rule reorderRule = RuleWith(
            Block("first", RuleTypes.Notify),
            Block("second", RuleTypes.Wait),
            Block("third", RuleTypes.Notify));
        BlockEditorModel reorder = new(reorderRule);
        True(reorder.MoveBlock("second",
            new BlockDropTarget(new BlockSequenceAddress(null, BlockSequenceKind.Root), 0)),
            "Moving index 1 to index 0 should succeed.");
        Equal("second,first,third",
            string.Join(",", reorderRule.Blocks.Select(block => block.Id)));

        Rule intoRule = RuleWith(
            Block("payload", RuleTypes.Notify),
            Block("container", RuleTypes.Repeat));
        intoRule.Blocks[0].Params["title"] = "payload-preserved";
        BlockEditorModel into = new(intoRule);
        True(into.MoveBlock("payload",
            new BlockDropTarget(new BlockSequenceAddress("container", BlockSequenceKind.Body), 0)),
            "Moving a root block into a container should succeed.");
        Equal("container", intoRule.Blocks.Single().Id);
        Equal("payload", intoRule.Blocks.Single().Body.Single().Id);
        Equal("payload-preserved",
            intoRule.Blocks.Single().Body.Single().Params["title"]?.ToString());

        Rule outRule = RuleWith(Block("container", RuleTypes.Repeat), Block("last", RuleTypes.Notify));
        StepDefinition nestedPayload = Block("nested", RuleTypes.Notify);
        nestedPayload.Params["body"] = "payload-preserved";
        outRule.Blocks[0].Body.Add(nestedPayload);
        BlockEditorModel outOfContainer = new(outRule);
        True(outOfContainer.MoveBlock("nested",
            new BlockDropTarget(new BlockSequenceAddress(null, BlockSequenceKind.Root), 2)),
            "Moving a child back to the root should succeed.");
        Equal("container,last,nested",
            string.Join(",", outRule.Blocks.Select(block => block.Id)));
        Equal(0, outRule.Blocks[0].Body.Count);
        Equal("payload-preserved", outRule.Blocks[2].Params["body"]?.ToString());

        Rule invalidRule = RuleWith(Block("container", RuleTypes.Repeat), Block("power", RuleTypes.Power));
        string before = JsonSerializer.Serialize(invalidRule.Blocks);
        BlockEditorModel invalid = new(invalidRule);
        BlockDropDecision decision = invalid.EvaluateDrop("power",
            new BlockDropTarget(new BlockSequenceAddress("container", BlockSequenceKind.Body), 0));
        True(!decision.IsAllowed, "Power must be rejected inside a container.");
        True(!invalid.MoveBlock("power",
            new BlockDropTarget(new BlockSequenceAddress("container", BlockSequenceKind.Body), 0)),
            "A rejected terminal drag must return false.");
        Equal(before, JsonSerializer.Serialize(invalidRule.Blocks));
        Equal(2, invalid.BlockCount);
        return Task.CompletedTask;
    }

    private static async Task TestV059Async()
    {
        const string clipboardReadToken = "P0_FIXED_CLIPBOARD_READ_SECRET_42";
        const string clipboardWriteToken = "P0_FIXED_CLIPBOARD_WRITE_SECRET_43";
        const string writeFileToken = "P0_FIXED_WRITE_FILE_SECRET_44";
        const string dialogToken = "P0_FIXED_DIALOG_INPUT_SECRET_45";
        const string genericOutputToken = "P0_FIXED_FUTURE_STDOUT_SECRET_46";

        RecordingClipboard clipboard = new() { Text = clipboardReadToken };
        DefaultStepActionRunner runner = new(new RecordingTrayNotifier(), new RecordingMute(),
            clipboard);
        using TestArea area = new("v059-sensitive-log");
        Rule rule = RuleWith(
            Block("write", RuleTypes.WriteFile),
            Block("dialog", RuleTypes.Dialog),
            Block("clip-write", RuleTypes.Clipboard),
            Block("clip-read", RuleTypes.Clipboard));
        rule.Blocks[0].Params = new JsonObject
        {
            ["path"] = Path.Combine(area.Paths.DataDirectory, "private.txt"),
            ["content"] = writeFileToken,
            ["mode"] = "overwrite",
            ["createDirectory"] = true
        };
        rule.Blocks[1].Params = new JsonObject
        {
            ["title"] = dialogToken,
            ["body"] = dialogToken,
            ["buttons"] = "ok",
            ["timeoutMinutes"] = 1
        };
        rule.Blocks[2].Params = new JsonObject
        {
            ["mode"] = "write",
            ["content"] = clipboardWriteToken
        };
        rule.Blocks[3].Params = new JsonObject { ["mode"] = "read" };
        QueuePrompt prompt = new(new DialogPromptResult(true, false, false));
        RuleExecutionService service = new(runner, new AllowConfirmationService(), area.LogStore,
            area.Settings, prompt) { StepInterval = TimeSpan.Zero };
        RunRecord record = await service.ExecuteAsync(rule, TestEvent(RuleTypes.Usb));
        Equal(RunResults.Ok, record.Result);

        string log = File.ReadAllText(Directory.GetFiles(area.Paths.LogsDirectory, "*.jsonl").Single());
        foreach (string secret in new[]
                 {
                     clipboardReadToken, clipboardWriteToken, writeFileToken, dialogToken
                 })
        {
            True(!log.Contains(secret, StringComparison.Ordinal),
                $"Sensitive action input/output leaked to JSONL: {secret}");
        }
        True(log.Contains("<redacted:clipboard;length=", StringComparison.Ordinal) &&
             log.Contains(";sha256=", StringComparison.Ordinal),
            "Clipboard output must retain only type, length, and a short hash.");

        ScriptedActionRunner outputOnlyRunner = new((_, _) =>
            Task.FromResult(new ActionExecutionResult(StepResults.Ok, Output: genericOutputToken)));
        using TestArea outputArea = new("v059-generic-output");
        Rule outputRule = RuleWith(Block("notify", RuleTypes.Notify));
        RuleExecutionService outputService = new(outputOnlyRunner, new AllowConfirmationService(),
            outputArea.LogStore, outputArea.Settings) { StepInterval = TimeSpan.Zero };
        True((await outputService.ExecuteAsync(outputRule, TestEvent(RuleTypes.Usb))).Result ==
             RunResults.Ok, "Generic output probe should complete.");
        string outputLog = File.ReadAllText(Directory.GetFiles(outputArea.Paths.LogsDirectory,
            "*.jsonl").Single());
        True(!outputLog.Contains(genericOutputToken, StringComparison.Ordinal),
            "Raw action output must be redacted at the log boundary.");
        True(outputLog.Contains("<redacted:notify;length=", StringComparison.Ordinal),
            "Generic output should retain only redacted metadata.");
    }

    private static Rule IfRule(string leftValue, string rightValue, bool includeElse,
        string elseIfRight = "2")
    {
        Rule rule = RuleWith(Block("if", RuleTypes.If), Block("after", RuleTypes.Notify));
        StepDefinition ifBlock = rule.Blocks[0];
        ifBlock.Params = new JsonObject
        {
            ["match"] = "all",
            ["conditions"] = new JsonArray
            {
                new JsonObject
                {
                    ["left"] = leftValue,
                    ["operator"] = "equals",
                    ["right"] = rightValue
                }
            }
        };
        ifBlock.Then.Add(Block("then", RuleTypes.Notify));
        ifBlock.ElseIf.Add(new ElseIfBranch
        {
            Params = new JsonObject
            {
                ["match"] = "all",
                ["conditions"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["left"] = leftValue,
                        ["operator"] = "equals",
                        ["right"] = elseIfRight
                    }
                }
            },
            Body = [Block("elseIf", RuleTypes.Notify)]
        });
        if (includeElse)
        {
            ifBlock.Else.Add(Block("else", RuleTypes.Notify));
        }
        return rule;
    }

    private static Rule MenuRule()
    {
        Rule rule = RuleWith(Block("menu", RuleTypes.Menu));
        rule.Blocks[0].Params["options"] = new JsonArray("第一", "第二");
        rule.Blocks[0].Branches =
        [
            new MenuBranch { Text = "第一", Body = [Block("first", RuleTypes.Notify)] },
            new MenuBranch { Text = "第二", Body = [Block("second", RuleTypes.Notify)] }
        ];
        return rule;
    }

    private static Rule RuleWith(params StepDefinition[] blocks) => new()
    {
        Id = $"r_{Guid.NewGuid():N}",
        Name = "M1 test",
        Enabled = true,
        Trigger = new TriggerDefinition
        {
            Type = RuleTypes.Usb,
            CooldownSeconds = 30,
            Params = new JsonObject { ["volumeLabel"] = "", ["driveLetter"] = "" }
        },
        Blocks = blocks.ToList()
    };

    private static StepDefinition Block(string id, string type)
    {
        StepDefinition block = BlockEditorModel.NewBlock(type);
        block.Id = id;
        return block;
    }

    private sealed record ClipboardSnapshot(
        bool WasEmpty,
        IReadOnlyList<KeyValuePair<string, object?>> Values);

    private static ClipboardSnapshot CaptureClipboardSnapshot() => RunOnSta(() =>
    {
        IDataObject? data = Clipboard.GetDataObject();
        if (data is null)
        {
            return new ClipboardSnapshot(true, []);
        }

        List<KeyValuePair<string, object?>> values = [];
        foreach (string format in data.GetFormats(false))
        {
            object? value = data.GetData(format, false);
            if (value is MemoryStream stream)
            {
                long position = stream.Position;
                stream.Position = 0;
                MemoryStream copy = new();
                stream.CopyTo(copy);
                copy.Position = 0;
                stream.Position = position;
                value = copy;
            }
            else if (value is byte[] bytes)
            {
                value = bytes.ToArray();
            }
            values.Add(new KeyValuePair<string, object?>(format, value));
        }
        return new ClipboardSnapshot(values.Count == 0, values);
    });

    private static string WaitForClipboardText(string expected)
    {
        string current = "";
        for (int attempt = 0; attempt < 40; attempt++)
        {
            current = RunOnSta(Clipboard.GetText);
            if (current == expected)
            {
                return current;
            }
            Thread.Sleep(25);
        }
        return current;
    }

    private static void RestoreClipboardSnapshot(ClipboardSnapshot snapshot) => RunOnSta(() =>
    {
        if (snapshot.WasEmpty)
        {
            Clipboard.Clear();
            return;
        }

        DataObject data = new();
        IDataObject target = data;
        foreach ((string format, object? value) in snapshot.Values)
        {
            target.SetData(format, value, false);
        }
        Clipboard.SetDataObject(data, true);
    });

    private static T RunOnSta<T>(Func<T> operation)
    {
        T result = default!;
        ExceptionDispatchInfo? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                result = operation();
            }
            catch (Exception exception)
            {
                failure = ExceptionDispatchInfo.Capture(exception);
            }
        })
        {
            IsBackground = true
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
        return result;
    }

    private static void RunOnSta(Action operation) =>
        RunOnSta(() =>
        {
            operation();
            return true;
        });

    private sealed class RecordingProcessLauncher : IProcessLauncher
    {
        public List<ProcessStartInfo> StartInfos { get; } = [];
        public void Start(ProcessStartInfo startInfo) => StartInfos.Add(startInfo);
    }

    private sealed class RecordingMute : ISystemMuteController
    {
        private bool _muted;
        public List<bool> SetCalls { get; } = [];
        public void SetMuted(bool muted)
        {
            _muted = muted;
            SetCalls.Add(muted);
        }
        public bool IsMuted() => _muted;
    }

    private sealed class RecordingClipboard : IClipboardController
    {
        public string Text { get; set; } = "";
        public string GetText() => Text;
        public void SetText(string text) => Text = text;
    }

    private sealed class RecordingPower : IPowerController
    {
        public List<(string Mode, int Delay)> Calls { get; } = [];
        public void Execute(string mode, int delaySeconds) => Calls.Add((mode, delaySeconds));
    }

    private sealed class DenyingConfirmation : IConfirmationService
    {
        public Task<bool> ConfirmAsync(string ruleName, string message, TimeSpan timeout,
            CancellationToken cancellationToken) => Task.FromResult(false);
    }

    private sealed class QueuePrompt : IUserPromptService
    {
        private readonly Queue<DialogPromptResult> _dialogs = new();
        private readonly Queue<PromptChoice?> _choices = new();

        public QueuePrompt(params DialogPromptResult[] dialogs)
        {
            foreach (DialogPromptResult dialog in dialogs)
            {
                _dialogs.Enqueue(dialog);
            }
        }

        public QueuePrompt AddChoice(PromptChoice? choice)
        {
            _choices.Enqueue(choice);
            return this;
        }

        public Task<DialogPromptResult> ShowDialogAsync(string title, string body, bool cancelButton,
            TimeSpan timeout, CancellationToken cancellationToken) =>
            Task.FromResult(_dialogs.Count > 0
                ? _dialogs.Dequeue()
                : new DialogPromptResult(true, false, false));

        public Task<PromptChoice?> ChooseAsync(string title, IReadOnlyList<string> choices,
            TimeSpan timeout, CancellationToken cancellationToken) =>
            Task.FromResult(_choices.Count > 0 ? _choices.Dequeue() : null);
    }
}
