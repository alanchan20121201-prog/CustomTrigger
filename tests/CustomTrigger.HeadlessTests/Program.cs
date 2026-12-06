using System.Text.Json.Nodes;
using CustomTrigger.Actions;
using CustomTrigger.Execution;
using CustomTrigger.Infrastructure;
using CustomTrigger.Models;
using CustomTrigger.Services;

namespace CustomTrigger.HeadlessTests;

/// <summary>
/// Engine-level M3 checks that run without WPF, so they execute on any OS:
///   dotnet run --project tests/CustomTrigger.HeadlessTests -c Release
/// The Windows harness (tests/CustomTrigger.Tests) runs the same scenarios plus
/// the editor, history, and UIA checks that need Windows.
/// </summary>
internal static class Program
{
    private static int _passed;
    private static readonly List<string> Failures = [];

    private static async Task<int> Main()
    {
        await RunAsync("set variable then notify by variable (V-058)",
            TestVariableInActionAsync);
        await RunAsync("previous output through list and item (V-059)",
            TestDataPipelineAsync);
        await RunAsync("type error fails the block and stops the chain (V-066)",
            TestTypeErrorAsync);
        await RunAsync("for-each item and index magic values (V-060)",
            TestLoopMagicAsync);
        await RunAsync("regex matches become a list, count becomes output (V-062)",
            TestRegexChainAsync);
        await RunAsync("validation: names, 32-variable limit, invalid regex",
            TestValidationAsync);
        await RunAsync("variable missing at runtime fails the block",
            TestMissingVariableAsync);
        await RunAsync("menu choice variable inside its branch (V-067)", TestMenuChoiceAsync);
        await RunAsync("ctrule round-trip keeps blocks and disables (V-075/V-076)",
            TestPackageRoundTripAsync);
        await RunAsync("ctrule rejects foreign files", TestPackageRejectsForeignFiles);
        await RunAsync("script blocks need the global switch and per-rule consent (V-068/V-069)",
            TestScriptValidation);
        await RunAsync("engine refuses scripts when the switch is off", TestScriptRefusalAsync);
        await RunAsync("V13: USB output snapshot resolves in action params", TestUsbOutputAsync);
        await RunAsync("V13: unavailable Wi-Fi output fails with an actionable message",
            TestUnavailableOutputAsync);
        await RunAsync("V13: prefix, unknown name, and trigger-param rejection are validated",
            TestTriggerOutputValidation);
        await RunAsync("V13: checkpoint stores and resumes the trigger snapshot",
            TestCheckpointSnapshotAsync);
        await RunAsync("V13: three data-aware templates validate", TestV13Templates);

        Console.WriteLine();
        Console.WriteLine($"M3 headless engine tests: {_passed} passed, {Failures.Count} failed");
        foreach (string failure in Failures)
        {
            Console.WriteLine("  FAIL " + failure);
        }
        return Failures.Count == 0 ? 0 : 1;
    }

    private static async Task TestVariableInActionAsync()
    {
        using TempArea area = new("vars");
        List<StepDefinition> seen = [];
        RuleExecutionService execution = NewExecution(area, new ScriptedRunner((step, _) =>
        {
            lock (seen)
            {
                seen.Add(step);
            }
            return Task.FromResult(ActionExecutionResult.Ok());
        }));

        Rule rule = MinimalRule("r_vars");
        rule.Steps =
        [
            SetVar("b_set", "問候", new JsonObject { ["literal"] = "早安" }),
            Notify("b_notify", "測試", new JsonObject { ["variable"] = "問候" })
        ];
        RunRecord record = await execution.ExecuteManualAsync(rule);
        Equal(RunResults.Ok, record.Result);
        Equal("早安", seen[0].Params["body"]!.ToString());
    }

    private static async Task TestDataPipelineAsync()
    {
        using TempArea area = new("pipeline");
        List<string> bodies = [];
        RuleExecutionService execution = NewExecution(area, new ScriptedRunner((step, _) =>
        {
            if (step.Type == RuleTypes.Notify)
            {
                bodies.Add(step.Params["body"]?.ToString() ?? "");
            }
            return Task.FromResult(ActionExecutionResult.Ok());
        }));

        Rule rule = MinimalRule("r_pipeline");
        rule.Steps =
        [
            new StepDefinition
            {
                Id = "b_list",
                Type = RuleTypes.List,
                Params = new JsonObject { ["items"] = "紅\n綠\n藍" }
            },
            new StepDefinition
            {
                Id = "b_item",
                Type = RuleTypes.GetItem,
                Params = new JsonObject
                {
                    ["list"] = new JsonObject { ["magic"] = "previousOutput" },
                    ["index"] = 2
                }
            },
            Notify("b_notify", "測試", new JsonObject { ["magic"] = "previousOutput" })
        ];
        RunRecord record = await execution.ExecuteManualAsync(rule);
        Equal(RunResults.Ok, record.Result);
        Equal("綠", bodies[0]);
    }

    private static async Task TestTypeErrorAsync()
    {
        using TempArea area = new("types");
        int actions = 0;
        RuleExecutionService execution = NewExecution(area, new ScriptedRunner((_, _) =>
        {
            actions++;
            return Task.FromResult(ActionExecutionResult.Ok());
        }));

        Rule rule = MinimalRule("r_type");
        rule.Steps =
        [
            new StepDefinition
            {
                Id = "b_number",
                Type = RuleTypes.Number,
                Params = new JsonObject { ["value"] = "abc" }
            },
            Notify("b_notify", "不該執行", "x")
        ];
        RunRecord record = await execution.ExecuteManualAsync(rule);
        Equal(RunResults.Failed, record.Result);
        Equal("type_error", record.Steps[0].ErrorCode);
        Equal(0, actions);
    }

    private static async Task TestLoopMagicAsync()
    {
        using TempArea area = new("loop");
        List<string> bodies = [];
        RuleExecutionService execution = NewExecution(area, new ScriptedRunner((step, _) =>
        {
            bodies.Add(step.Params["body"]?.ToString() ?? "");
            return Task.FromResult(ActionExecutionResult.Ok());
        }));

        Rule rule = MinimalRule("r_loop");
        rule.Steps =
        [
            new StepDefinition
            {
                Id = "b_list",
                Type = RuleTypes.List,
                Params = new JsonObject { ["items"] = """["蘋果","香蕉"]""" }
            },
            new StepDefinition
            {
                Id = "b_each",
                Type = RuleTypes.ForEach,
                Params = new JsonObject
                {
                    ["items"] = new JsonObject { ["magic"] = "previousOutput" }
                },
                Body =
                [
                    Notify("b_item", "項目", new JsonObject { ["magic"] = "item" }),
                    Notify("b_index", "索引", new JsonObject { ["magic"] = "index" })
                ]
            }
        ];
        RunRecord record = await execution.ExecuteManualAsync(rule);
        Equal(RunResults.Ok, record.Result);
        Equal("蘋果,1,香蕉,2", string.Join(",", bodies));
    }

    private static async Task TestRegexChainAsync()
    {
        using TempArea area = new("regex");
        List<string> bodies = [];
        RuleExecutionService execution = NewExecution(area, new ScriptedRunner((step, _) =>
        {
            bodies.Add(step.Params["body"]?.ToString() ?? "");
            return Task.FromResult(ActionExecutionResult.Ok());
        }));

        Rule rule = MinimalRule("r_regex");
        rule.Steps =
        [
            new StepDefinition
            {
                Id = "b_text",
                Type = RuleTypes.Text,
                Params = new JsonObject
                {
                    ["parts"] = new JsonArray(new JsonObject { ["literal"] = "a1 b22 c333" })
                }
            },
            new StepDefinition
            {
                Id = "b_regex",
                Type = RuleTypes.RegexBlock,
                Params = new JsonObject
                {
                    ["text"] = new JsonObject { ["magic"] = "previousOutput" },
                    ["pattern"] = "\\d+",
                    ["mode"] = "all"
                }
            },
            new StepDefinition
            {
                Id = "b_count",
                Type = RuleTypes.Count,
                Params = new JsonObject
                {
                    ["list"] = new JsonObject { ["magic"] = "previousOutput" }
                }
            },
            Notify("b_notify", "符合數量", new JsonObject { ["magic"] = "previousOutput" })
        ];
        RunRecord record = await execution.ExecuteManualAsync(rule);
        Equal(RunResults.Ok, record.Result);
        Equal("3", bodies[0]);
    }

    private static async Task TestMissingVariableAsync()
    {
        using TempArea area = new("missing");
        RuleExecutionService execution = NewExecution(area, new ScriptedRunner((_, _) =>
            Task.FromResult(ActionExecutionResult.Ok())));

        Rule rule = MinimalRule("r_missing");
        rule.Steps = [Notify("b_notify", "測試", new JsonObject { ["variable"] = "不存在" })];
        RunRecord record = await execution.ExecuteManualAsync(rule);
        Equal(RunResults.Failed, record.Result);
        Equal("variable_not_found", record.Steps[0].ErrorCode);
    }

    private static Task TestValidationAsync()
    {
        Rule badName = MinimalRule("r_bad_name");
        badName.Steps = [SetVar("b_set", "bad name", new JsonObject { ["literal"] = "x" })];
        True(!RuleValidator.Validate(badName).IsValid, "bad variable name rejected");

        Rule badRegex = MinimalRule("r_bad_regex");
        badRegex.Steps =
        [
            new StepDefinition
            {
                Id = "b_regex",
                Type = RuleTypes.RegexBlock,
                Params = new JsonObject
                {
                    ["text"] = "x",
                    ["pattern"] = "(",
                    ["mode"] = "first"
                }
            }
        ];
        True(!RuleValidator.Validate(badRegex).IsValid, "invalid regex rejected");

        Rule tooMany = MinimalRule("r_many");
        List<StepDefinition> blocks = [];
        for (int index = 0; index <= 32; index++)
        {
            blocks.Add(SetVar($"b_set_{index}", $"v{index}",
                new JsonObject { ["literal"] = index }));
        }
        tooMany.Steps = blocks;
        True(!RuleValidator.Validate(tooMany).IsValid, "33 variables rejected");

        Rule expression = MinimalRule("r_expression");
        expression.Steps =
        [
            Notify("b_notify", "測試", new JsonObject { ["variable"] = "稍後才設定" })
        ];
        True(RuleValidator.Validate(expression).IsValid,
            "variable reference before its set block is allowed");
        return Task.CompletedTask;
    }

    private static async Task TestMenuChoiceAsync()
    {
        using TempArea area = new("menu");
        List<string> bodies = [];
        RuleExecutionService execution = NewExecution(area, new ScriptedRunner((step, _) =>
        {
            bodies.Add(step.Params["body"]?.ToString() ?? "");
            return Task.FromResult(ActionExecutionResult.Ok());
        }), new FixedPromptService(choiceIndex: 1));

        Rule rule = MinimalRule("r_menu");
        rule.Steps =
        [
            new StepDefinition
            {
                Id = "b_menu",
                Type = RuleTypes.Menu,
                Params = new JsonObject { ["options"] = new JsonArray("A", "B") },
                Branches =
                [
                    new MenuBranch
                    {
                        Text = "A",
                        Body = [Notify("b_a", "選單", new JsonObject { ["literal"] = "選了 A" })]
                    },
                    new MenuBranch
                    {
                        Text = "B",
                        Body = [Notify("b_b", "選單", new JsonObject { ["magic"] = "menuChoice" })]
                    }
                ]
            }
        ];
        RunRecord record = await execution.ExecuteManualAsync(rule);
        Equal(RunResults.Ok, record.Result);
        Equal("B", bodies[0]);
    }

    private static Task TestPackageRoundTripAsync()
    {
        Rule original = MinimalRule("r_export");
        original.Name = "匯出測試";
        original.ScriptConsent = true;
        original.Steps =
        [
            new StepDefinition
            {
                Id = "b_repeat",
                Type = RuleTypes.Repeat,
                Params = new JsonObject { ["count"] = 2 },
                Body =
                [
                    SetVar("b_set", "名字", new JsonObject { ["literal"] = "小華" }),
                    Notify("b_notify", "問候", new JsonObject { ["variable"] = "名字" })
                ]
            }
        ];

        string json = RulePackageService.Export([original]);
        RuleImportResult imported = RulePackageService.Import(json);
        True(imported.IsValid, imported.Error ?? "import should succeed");
        Equal(1, imported.Rules.Count);
        Rule rule = imported.Rules[0];
        True(rule.Id != original.Id, "imported rule gets a new id");
        False(rule.Enabled, "imported rule is disabled");
        False(rule.ScriptConsent, "imported script consent is cleared");
        Equal(1, rule.Blocks.Count);
        Equal(RuleTypes.Repeat, rule.Blocks[0].Type);
        Equal(2, rule.Blocks[0].Body.Count);
        Equal("名字", rule.Blocks[0].Body[0].Params["name"]!.ToString());
        Equal("名字", rule.Blocks[0].Body[1].Params["body"]!["variable"]!.ToString());
        True(rule.Blocks[0].Id != original.Blocks[0].Id, "block ids are regenerated");
        return Task.CompletedTask;
    }

    private static Task TestPackageRejectsForeignFiles()
    {
        True(!RulePackageService.Import("not json").IsValid, "garbage rejected");
        True(!RulePackageService.Import("""{"format":"SomethingElse","formatVersion":1,"rules":[]}""")
            .IsValid, "foreign format rejected");
        True(!RulePackageService.Import(
                """{"format":"CustomTrigger.Rules","formatVersion":99,"rules":[]}""").IsValid,
            "unknown version rejected");
        return Task.CompletedTask;
    }

    private static Task TestScriptValidation()
    {
        Rule scripted = MinimalRule("r_script");
        scripted.Steps =
        [
            new StepDefinition
            {
                Id = "b_script",
                Type = RuleTypes.Script,
                Params = new JsonObject
                {
                    ["language"] = "powershell",
                    ["script"] = "Write-Output 'hi'",
                    ["timeoutSeconds"] = 60
                }
            }
        ];

        ValidationResult off = RuleValidator.Validate(scripted, allowScripts: false);
        True(!off.IsValid, "script rule rejected while the switch is off");
        True(off.Errors.Any(error => error.Contains("腳本積木未開啟")),
            "switch-off error explains the setting");

        ValidationResult noConsent = RuleValidator.Validate(scripted, allowScripts: true);
        True(!noConsent.IsValid, "script rule rejected without per-rule consent");
        True(noConsent.Errors.Any(error => error.Contains("勾選")),
            "consent error is explicit");

        scripted.ScriptConsent = true;
        True(RuleValidator.Validate(scripted, allowScripts: true).IsValid,
            "script rule validates with switch and consent");

        Rule badLanguage = scripted.Clone();
        badLanguage.Steps[0].Params["language"] = "python";
        True(!RuleValidator.Validate(badLanguage, allowScripts: true).IsValid,
            "unsupported script language rejected");

        Rule badTimeout = scripted.Clone();
        badTimeout.Steps[0].Params["timeoutSeconds"] = 5;
        True(!RuleValidator.Validate(badTimeout, allowScripts: true).IsValid,
            "timeout below 15 seconds rejected");
        return Task.CompletedTask;
    }

    private static async Task TestScriptRefusalAsync()
    {
        using TempArea area = new("script-off");
        RuleExecutionService execution = NewExecution(area, new ScriptedRunner((_, _) =>
            Task.FromResult(ActionExecutionResult.Ok())));

        Rule rule = MinimalRule("r_script_off");
        rule.ScriptConsent = true;
        rule.Steps =
        [
            new StepDefinition
            {
                Id = "b_script",
                Type = RuleTypes.Script,
                Params = new JsonObject
                {
                    ["language"] = "powershell",
                    ["script"] = "Write-Output 'hi'",
                    ["timeoutSeconds"] = 60
                }
            }
        ];
        RunRecord record = await execution.ExecuteManualAsync(rule);
        Equal(RunResults.Failed, record.Result);
        Equal("invalid_rule", record.Steps[0].ErrorCode);
    }

    private static async Task TestUsbOutputAsync()
    {
        using TempArea area = new("v13-usb");
        List<StepDefinition> seen = [];
        RuleExecutionService execution = NewExecution(area, new ScriptedRunner((step, _) =>
        {
            lock (seen)
            {
                seen.Add(step);
            }
            return Task.FromResult(ActionExecutionResult.Ok());
        }));

        Rule rule = MinimalRule("r_v13_usb");
        rule.Steps =
        [
            Notify("b_notify", "USB", new JsonObject { ["trigger"] = "usb.driveLetter" })
        ];
        RunRecord record = await execution.ExecuteAsync(rule, new TriggerEvent
        {
            TriggerType = RuleTypes.Usb,
            Source = "usb:E:",
            Data = new JsonObject { ["volumeLabel"] = "BACKUP", ["driveLetter"] = "E:" }
        });
        Equal(RunResults.Ok, record.Result);
        Equal("E:", seen[0].Params["body"]!.ToString());
    }

    private static async Task TestUnavailableOutputAsync()
    {
        using TempArea area = new("v13-wifi-off");
        int calls = 0;
        RuleExecutionService execution = NewExecution(area, new ScriptedRunner((_, _) =>
        {
            calls++;
            return Task.FromResult(ActionExecutionResult.Ok());
        }));

        Rule rule = MinimalRule("r_v13_wifi");
        rule.Trigger = new TriggerDefinition
        {
            Type = RuleTypes.Wifi,
            Params = new JsonObject { ["ssids"] = "CompanyWiFi" }
        };
        rule.Steps =
        [
            Notify("b_notify", "Wi-Fi", new JsonObject { ["trigger"] = "wifi.ssid" })
        ];
        RunRecord record = await execution.ExecuteAsync(rule, new TriggerEvent
        {
            TriggerType = RuleTypes.Wifi,
            Source = "wifi:<only-connection-state>",
            Data = new JsonObject { ["ssid"] = "", ["ssidKnown"] = false }
        });
        Equal(RunResults.Failed, record.Result);
        Equal(0, calls);
        Equal("trigger_output_unavailable", record.Steps[0].ErrorCode);
        True(record.Steps[0].Error!.Contains("Wi-Fi 名稱", StringComparison.Ordinal),
            "error names the unavailable output");
    }

    private static Task TestTriggerOutputValidation()
    {
        Rule valid = MinimalRule("r_v13_valid");
        valid.Steps = [Notify("b_ok", "USB", new JsonObject { ["trigger"] = "usb.driveLetter" })];
        True(RuleValidator.Validate(valid).IsValid, "matching prefix validates");

        Rule wrongPrefix = valid.Clone();
        wrongPrefix.Steps = [Notify("b_bad", "USB", new JsonObject { ["trigger"] = "wifi.ssid" })];
        ValidationResult prefix = RuleValidator.Validate(wrongPrefix);
        False(prefix.IsValid, "wrong prefix is rejected");
        True(prefix.Errors.Any(error => error.Contains("不能引用", StringComparison.Ordinal)),
            "prefix error is actionable");

        Rule unknown = valid.Clone();
        unknown.Steps = [Notify("b_bad", "USB", new JsonObject { ["trigger"] = "usb.bogus" })];
        ValidationResult unknownResult = RuleValidator.Validate(unknown);
        False(unknownResult.IsValid, "unknown output name is rejected");
        True(unknownResult.Errors.Any(error => error.Contains("可用的是", StringComparison.Ordinal)),
            "unknown-name error lists available outputs");

        Rule selfReference = valid.Clone();
        selfReference.Trigger.Params["driveLetter"] = new JsonObject
        {
            ["trigger"] = "usb.driveLetter"
        };
        ValidationResult self = RuleValidator.Validate(selfReference);
        False(self.IsValid, "trigger parameters cannot reference trigger outputs");
        return Task.CompletedTask;
    }

    private static async Task TestCheckpointSnapshotAsync()
    {
        using TempArea area = new("v13-resume");
        List<StepDefinition> seen = [];
        RuleExecutionService execution = NewExecution(area, new ScriptedRunner((step, _) =>
        {
            lock (seen)
            {
                seen.Add(step);
            }
            return Task.FromResult(ActionExecutionResult.Ok());
        }));

        Rule rule = MinimalRule("r_v13_resume");
        rule.Steps =
        [
            Notify("b_notify", "USB", new JsonObject { ["trigger"] = "usb.driveLetter" })
        ];
        RunCheckpoint checkpoint = new()
        {
            RunId = "run_v13_resume",
            RuleId = rule.Id,
            RuleName = rule.Name,
            RuleHash = RuleHash.Compute(rule),
            State = "waiting",
            TriggerType = RuleTypes.Usb,
            Source = "usb:Z:",
            StartedAt = DateTimeOffset.Now,
            Stack = [new CheckpointFrame { SequenceKind = "root", Index = -1, Remaining = 0 }],
            TriggerOutputs = new JsonObject
            {
                ["driveLetter"] = "Z:",
                ["label"] = "OLD",
                ["hasLabel"] = true
            }
        };
        new RunCheckpointStore(area.Paths).Save(checkpoint);
        True(new RunCheckpointStore(area.Paths).TryLoad(checkpoint.RunId, out RunCheckpoint? loaded),
            "checkpoint round-trips");
        Equal("Z:", loaded!.TriggerOutputs!["driveLetter"]!.ToString());

        RunRecord record = await execution.ResumeFromCheckpointAsync(rule, checkpoint);
        Equal(RunResults.Ok, record.Result);
        Equal("Z:", seen[0].Params["body"]!.ToString());
    }

    private static Task TestV13Templates()
    {
        string[] keys = ["usb-report", "wifi-reminder", "folder-log"];
        foreach (string key in keys)
        {
            Rule rule = TemplateFactory.CloneTemplate(key);
            ValidationResult validation = RuleValidator.Validate(rule);
            True(validation.IsValid,
                $"{key} template validates: {string.Join("; ", validation.Errors)}");
        }
        Rule report = TemplateFactory.CloneTemplate("usb-report");
        True(report.Steps[0].Params["parts"]!.ToJsonString().Contains("usb.driveLetter"),
            "USB report template uses the drive letter output");
        return Task.CompletedTask;
    }

    private static Rule MinimalRule(string id) => new()
    {
        Id = id,
        Name = id,
        Enabled = true,
        Trigger = new TriggerDefinition
        {
            Type = RuleTypes.Usb,
            CooldownSeconds = 30,
            Params = new JsonObject { ["volumeLabel"] = "", ["driveLetter"] = "" }
        },
        Steps = []
    };

    private static StepDefinition SetVar(string id, string name, JsonNode value) => new()
    {
        Id = id,
        Type = RuleTypes.SetVar,
        Params = new JsonObject { ["name"] = name, ["value"] = value }
    };

    private static StepDefinition Notify(string id, string title, JsonNode body) => new()
    {
        Id = id,
        Type = RuleTypes.Notify,
        Params = new JsonObject { ["title"] = title, ["body"] = body }
    };

    private static RuleExecutionService NewExecution(TempArea area, IStepActionRunner runner,
        IUserPromptService? prompts = null) =>
        new(runner, new AllowConfirmationService(), area.LogStore, area.Settings,
            promptService: prompts, paths: area.Paths)
        {
            StepInterval = TimeSpan.Zero,
            StepTimeout = TimeSpan.FromSeconds(2),
            ConfirmationTimeout = TimeSpan.FromMilliseconds(150)
        };

    private static async Task RunAsync(string name, Func<Task> test)
    {
        try
        {
            await test();
            _passed++;
            Console.WriteLine($"PASS  {name}");
        }
        catch (Exception exception)
        {
            Failures.Add($"{name}: {exception.Message}");
            Console.WriteLine($"FAIL  {name}: {exception.Message}");
        }
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"expected <{expected}> but was <{actual}>");
        }
    }

    private static void True(bool condition, string label)
    {
        if (!condition)
        {
            throw new InvalidOperationException(label);
        }
    }

    private static void False(bool condition, string label)
    {
        if (condition)
        {
            throw new InvalidOperationException(label);
        }
    }

    private sealed class FixedPromptService(int choiceIndex) : IUserPromptService
    {
        public Task<DialogPromptResult> ShowDialogAsync(string title, string body,
            bool cancelButton, TimeSpan timeout, CancellationToken cancellationToken) =>
            Task.FromResult(new DialogPromptResult(true, false, false));

        public Task<PromptChoice?> ChooseAsync(string title, IReadOnlyList<string> choices,
            TimeSpan timeout, CancellationToken cancellationToken) =>
            Task.FromResult<PromptChoice?>(new PromptChoice(choices[choiceIndex], choiceIndex));
    }

    private sealed class ScriptedRunner(
        Func<StepDefinition, CancellationToken, Task<ActionExecutionResult>> action)
        : IStepActionRunner
    {
        public Task<ActionExecutionResult> ExecuteAsync(StepDefinition step,
            CancellationToken cancellationToken) => action(step, cancellationToken);
    }

    private sealed class TempArea : IDisposable
    {
        private readonly string _root;

        public TempArea(string name)
        {
            _root = Path.Combine(Path.GetTempPath(), "CustomTrigger.Headless",
                $"{name}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(_root);
            Paths = AppPaths.FromArgs([], _root);
            Paths.EnsureDirectories();
            Settings = new SettingsModel();
            LogStore = new RunLogStore(Paths, Settings);
        }

        public AppPaths Paths { get; }

        public SettingsModel Settings { get; }

        public RunLogStore LogStore { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
