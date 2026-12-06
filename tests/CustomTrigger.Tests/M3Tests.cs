using System.Text.Json.Nodes;
using CustomTrigger.Actions;
using CustomTrigger.Execution;
using CustomTrigger.Models;
using CustomTrigger.Services;

namespace CustomTrigger.Tests;

internal static partial class Program
{
    private static async Task TestM3VariablesAndMagicAsync()
    {
        using TestArea area = new("m3-variables");
        List<StepDefinition> seen = [];
        ScriptedActionRunner runner = new((step, _) =>
        {
            lock (seen)
            {
                seen.Add(step);
            }
            return Task.FromResult(ActionExecutionResult.Ok());
        });
        RuleExecutionService execution = NewPathExecution(area, runner);

        Rule rule = MinimalRule("r_m3_vars");
        rule.Steps =
        [
            new StepDefinition
            {
                Id = "b_set",
                Type = RuleTypes.SetVar,
                Params = new JsonObject
                {
                    ["name"] = "問候",
                    ["value"] = new JsonObject { ["literal"] = "早安" }
                }
            },
            new StepDefinition
            {
                Id = "b_notify",
                Type = RuleTypes.Notify,
                Params = new JsonObject
                {
                    ["title"] = "測試",
                    ["body"] = new JsonObject { ["variable"] = "問候" }
                }
            }
        ];

        RunRecord record = await execution.ExecuteManualAsync(rule);
        Equal(RunResults.Ok, record.Result);
        Equal(1, seen.Count);
        Equal("早安", seen[0].Params["body"]!.GetValue<string>());

        // A missing variable fails the block instead of silently sending an empty body.
        Rule missing = MinimalRule("r_m3_missing");
        missing.Steps =
        [
            new StepDefinition
            {
                Id = "b_notify",
                Type = RuleTypes.Notify,
                Params = new JsonObject
                {
                    ["title"] = "測試",
                    ["body"] = new JsonObject { ["variable"] = "不存在" }
                }
            }
        ];
        RunRecord missingRecord = await execution.ExecuteManualAsync(missing);
        Equal(RunResults.Failed, missingRecord.Result);
        Equal("variable_not_found", missingRecord.Steps[0].ErrorCode);
    }

    private static async Task TestM3DataPipelineAsync()
    {
        using TestArea area = new("m3-pipeline");
        List<string> bodies = [];
        ScriptedActionRunner runner = new((step, _) =>
        {
            if (step.Type == RuleTypes.Notify)
            {
                bodies.Add(step.Params["body"]?.ToString() ?? "");
            }
            return Task.FromResult(ActionExecutionResult.Ok());
        });
        RuleExecutionService execution = NewPathExecution(area, runner);

        Rule rule = MinimalRule("r_m3_pipeline");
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
            new StepDefinition
            {
                Id = "b_notify",
                Type = RuleTypes.Notify,
                Params = new JsonObject
                {
                    ["title"] = "測試",
                    ["body"] = new JsonObject { ["magic"] = "previousOutput" }
                }
            }
        ];

        RunRecord record = await execution.ExecuteManualAsync(rule);
        Equal(RunResults.Ok, record.Result);
        Equal("綠", bodies[0]);
    }

    private static async Task TestM3TypeErrorsAsync()
    {
        using TestArea area = new("m3-types");
        int actions = 0;
        ScriptedActionRunner runner = new((_, _) =>
        {
            actions++;
            return Task.FromResult(ActionExecutionResult.Ok());
        });
        RuleExecutionService execution = NewPathExecution(area, runner);

        Rule rule = MinimalRule("r_m3_type_error");
        rule.Steps =
        [
            new StepDefinition
            {
                Id = "b_number",
                Type = RuleTypes.Number,
                Params = new JsonObject { ["value"] = "abc" }
            },
            new StepDefinition
            {
                Id = "b_notify",
                Type = RuleTypes.Notify,
                Params = new JsonObject { ["title"] = "不該執行", ["body"] = "x" }
            }
        ];

        RunRecord record = await execution.ExecuteManualAsync(rule);
        Equal(RunResults.Failed, record.Result);
        Equal("type_error", record.Steps[0].ErrorCode);
        Equal(0, actions);
    }

    private static async Task TestM3LoopMagicAsync()
    {
        using TestArea area = new("m3-loop");
        List<string> bodies = [];
        ScriptedActionRunner runner = new((step, _) =>
        {
            bodies.Add(step.Params["body"]?.ToString() ?? "");
            return Task.FromResult(ActionExecutionResult.Ok());
        });
        RuleExecutionService execution = NewPathExecution(area, runner);

        Rule rule = MinimalRule("r_m3_loop");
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
                    new StepDefinition
                    {
                        Id = "b_item",
                        Type = RuleTypes.Notify,
                        Params = new JsonObject
                        {
                            ["title"] = "項目",
                            ["body"] = new JsonObject { ["magic"] = "item" }
                        }
                    },
                    new StepDefinition
                    {
                        Id = "b_index",
                        Type = RuleTypes.Notify,
                        Params = new JsonObject
                        {
                            ["title"] = "索引",
                            ["body"] = new JsonObject { ["magic"] = "index" }
                        }
                    }
                ]
            }
        ];

        RunRecord record = await execution.ExecuteManualAsync(rule);
        Equal(RunResults.Ok, record.Result);
        Equal(4, bodies.Count);
        Equal("蘋果,1,香蕉,2", string.Join(",", bodies));
    }

    private static async Task TestM3RegexChainAsync()
    {
        using TestArea area = new("m3-regex");
        List<string> bodies = [];
        ScriptedActionRunner runner = new((step, _) =>
        {
            bodies.Add(step.Params["body"]?.ToString() ?? "");
            return Task.FromResult(ActionExecutionResult.Ok());
        });
        RuleExecutionService execution = NewPathExecution(area, runner);

        Rule rule = MinimalRule("r_m3_regex");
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
                Params = new JsonObject { ["list"] = new JsonObject { ["magic"] = "previousOutput" } }
            },
            new StepDefinition
            {
                Id = "b_notify",
                Type = RuleTypes.Notify,
                Params = new JsonObject
                {
                    ["title"] = "符合數量",
                    ["body"] = new JsonObject { ["magic"] = "previousOutput" }
                }
            }
        ];

        RunRecord record = await execution.ExecuteManualAsync(rule);
        Equal(RunResults.Ok, record.Result);
        Equal("3", bodies[0]);
    }

    private static Task TestM3ValidationAsync()
    {
        Rule badName = MinimalRule("r_m3_bad_name");
        badName.Steps =
        [
            new StepDefinition
            {
                Id = "b_set",
                Type = RuleTypes.SetVar,
                Params = new JsonObject
                {
                    ["name"] = "bad name",
                    ["value"] = new JsonObject { ["literal"] = "x" }
                }
            }
        ];
        ValidationResult badNameResult = RuleValidator.Validate(badName);
        True(!badNameResult.IsValid, "invalid variable name must be rejected.");
        True(badNameResult.Errors.Any(error => error.Contains("變數名稱")),
            "the variable-name error must be explained.");

        Rule expression = MinimalRule("r_m3_expression");
        expression.Steps =
        [
            new StepDefinition
            {
                Id = "b_notify",
                Type = RuleTypes.Notify,
                Params = new JsonObject
                {
                    ["title"] = "測試",
                    ["body"] = new JsonObject { ["variable"] = "稍後才設定" }
                }
            }
        ];
        True(RuleValidator.Validate(expression).IsValid,
            "a variable reference may be validated before the set block is added.");

        Rule tooMany = MinimalRule("r_m3_many_vars");
        List<StepDefinition> blocks = [];
        for (int index = 0; index <= VariableLimit; index++)
        {
            blocks.Add(new StepDefinition
            {
                Id = $"b_set_{index}",
                Type = RuleTypes.SetVar,
                Params = new JsonObject
                {
                    ["name"] = $"v{index}",
                    ["value"] = new JsonObject { ["literal"] = index }
                }
            });
        }
        tooMany.Steps = blocks;
        ValidationResult tooManyResult = RuleValidator.Validate(tooMany);
        True(!tooManyResult.IsValid, "more than 32 variables must be rejected.");

        Rule badRegex = MinimalRule("r_m3_bad_regex");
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
        True(!RuleValidator.Validate(badRegex).IsValid,
            "an invalid regular expression must be rejected at save time.");

        return Task.CompletedTask;
    }

    private const int VariableLimit = 32;
}
