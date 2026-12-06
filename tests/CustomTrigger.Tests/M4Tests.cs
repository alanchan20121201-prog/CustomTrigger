using System.IO;
using System.Text.Json.Nodes;
using CustomTrigger.Actions;
using CustomTrigger.Execution;
using CustomTrigger.Models;
using CustomTrigger.Services;

namespace CustomTrigger.Tests;

internal static partial class Program
{
    /// <summary>
    /// Executes a real cmd script. Windows-only; the switch and consent rules are
    /// also covered headlessly in tests/CustomTrigger.HeadlessTests.
    /// </summary>
    private static async Task TestM4ScriptExecutionAsync()
    {
        using TestArea area = new("m4-script");
        area.Settings.AllowScripts = true;
        RuleExecutionService execution = NewPathExecution(area,
            new ScriptedActionRunner((_, _) => Task.FromResult(ActionExecutionResult.Ok())));

        Rule rule = MinimalRule("r_m4_script");
        rule.ScriptConsent = true;
        rule.Steps =
        [
            new StepDefinition
            {
                Id = "b_script",
                Type = RuleTypes.Script,
                Params = new JsonObject
                {
                    ["language"] = "cmd",
                    ["script"] = "echo hi",
                    ["timeoutSeconds"] = 30
                }
            }
        ];

        RunRecord record = await execution.ExecuteManualAsync(rule);
        Equal(RunResults.Ok, record.Result);
        True(record.Steps[0].Output?.Contains("hi") == true, "cmd stdout must be captured");
        Equal(0, record.Steps[0].ScriptExitCode);
        Equal("echo hi", record.Steps[0].ScriptCommand);

        string[] logs = Directory.GetFiles(area.Paths.LogsDirectory, "*.jsonl");
        True(logs.Length > 0, "a run log must exist");
        string log = File.ReadAllText(logs[^1]);
        True(log.Contains("echo hi"), "the script body must be logged");
        True(log.Contains("scriptExitCode"), "the exit code must be logged");
    }

    private static async Task TestM4ScriptRefusalWithoutConsentAsync()
    {
        using TestArea area = new("m4-script-consent");
        area.Settings.AllowScripts = true;
        RuleExecutionService execution = NewPathExecution(area,
            new ScriptedActionRunner((_, _) => Task.FromResult(ActionExecutionResult.Ok())));

        Rule rule = MinimalRule("r_m4_no_consent");
        rule.Steps =
        [
            new StepDefinition
            {
                Id = "b_script",
                Type = RuleTypes.Script,
                Params = new JsonObject
                {
                    ["language"] = "cmd",
                    ["script"] = "echo hi",
                    ["timeoutSeconds"] = 30
                }
            }
        ];
        RunRecord record = await execution.ExecuteManualAsync(rule);
        Equal(RunResults.Failed, record.Result);
        Equal("invalid_rule", record.Steps[0].ErrorCode);
    }

    private static Task TestM4ImportDisablesAsync()
    {
        Rule source = MinimalRule("r_m4_source");
        source.Name = "匯入來源";
        source.ScriptConsent = true;
        source.Steps =
        [
            new StepDefinition
            {
                Id = "b_set",
                Type = RuleTypes.SetVar,
                Params = new JsonObject
                {
                    ["name"] = "名字",
                    ["value"] = new JsonObject { ["literal"] = "小華" }
                }
            },
            new StepDefinition
            {
                Id = "b_notify",
                Type = RuleTypes.Notify,
                Params = new JsonObject
                {
                    ["title"] = "問候",
                    ["body"] = new JsonObject { ["variable"] = "名字" }
                }
            }
        ];

        string json = RulePackageService.Export([source]);
        RuleImportResult imported = RulePackageService.Import(json);
        True(imported.IsValid, imported.Error ?? "import should succeed");
        Equal(1, imported.Rules.Count);
        True(!imported.Rules[0].Enabled, "imported rules must be disabled");
        True(!imported.Rules[0].ScriptConsent, "script consent must be cleared on import");
        True(imported.Rules[0].Id != source.Id, "imported id must be new");
        Equal("名字", imported.Rules[0].Blocks[0].Params["name"]!.ToString());
        return Task.CompletedTask;
    }
}
