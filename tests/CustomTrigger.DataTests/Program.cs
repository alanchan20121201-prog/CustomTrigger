using System.Text.Json.Nodes;
using CustomTrigger.Data;
using CustomTrigger.Models;

namespace CustomTrigger.DataTests;

/// <summary>
/// Pure-logic M3 checks (DESIGN §21.4). Runs on any OS with the .NET SDK:
///   dotnet run --project tests/CustomTrigger.DataTests -c Release
/// The Windows harness (tests/CustomTrigger.Tests) covers the same semantics
/// through the real execution engine and the editor.
/// </summary>
internal static class Program
{
    private static int _passed;
    private static readonly List<string> Failures = [];

    private static int Main()
    {
        Run("literal, variable and magic resolution", TestResolution);
        Run("variable names and the 32-variable limit", TestVariables);
        Run("type conversions and limits", TestConversions);
        Run("condition operators (V-065)", TestConditions);
        Run("comparison type error", TestComparisonTypeError);
        Run("invalid regex fails loudly", TestInvalidRegex);
        Run("isEmpty rejects numbers", TestEmptyOnNumber);
        Run("text block composes parts", TestTextBlock);
        Run("number block rejects text (V-066)", TestNumberBlock);
        Run("list block reads lines and JSON", TestListBlock);
        Run("dictionary block reads JSON", TestDictionaryBlock);
        Run("list/dictionary access and errors (V-064)", TestCollectionAccess);
        Run("JSON parsing with a key chain (V-061)", TestJsonChain);
        Run("regular expressions (V-062)", TestRegex);
        Run("string operations (V-063)", TestStringOperations);
        Run("set variable and previous output (V-058/V-059)", TestSetVariable);
        Run("loop and menu magic values (V-060/V-067)", TestMagicValues);
        Run("environment conditions", TestEnvironmentConditions);

        Console.WriteLine();
        Console.WriteLine($"M3 data tests: {_passed} passed, {Failures.Count} failed");
        foreach (string failure in Failures)
        {
            Console.WriteLine("  FAIL " + failure);
        }
        return Failures.Count == 0 ? 0 : 1;
    }

    private static void TestResolution()
    {
        VariableStore variables = new();
        variables.Set("資料夾", CtValue.OfText("D:\\工作"));
        ValueContext context = new(variables)
        {
            PreviousOutput = CtValue.OfNumber(42),
            CurrentItem = CtValue.OfText("項目A"),
            CurrentIndex = 2,
            MenuChoice = "第二個"
        };

        Equal("D:\\工作", ValueExpression.ResolveText(new JsonObject
        {
            ["variable"] = "資料夾"
        }, context));
        Equal("42", ValueExpression.ResolveText(new JsonObject
        {
            ["magic"] = "previousOutput"
        }, context));
        Equal("項目A", ValueExpression.ResolveText(new JsonObject
        {
            ["magic"] = "item"
        }, context));
        Equal("2", ValueExpression.ResolveText(new JsonObject { ["magic"] = "index" }, context));
        Equal("第二個", ValueExpression.ResolveText(new JsonObject
        {
            ["magic"] = "menuChoice"
        }, context));
        Equal("hello", ValueExpression.ResolveText(new JsonObject
        {
            ["literal"] = "hello"
        }, context));
        Equal("plain", ValueExpression.ResolveText("plain", context));
    }

    private static void TestVariables()
    {
        VariableStore variables = new();
        variables.Set("合法_名稱1", CtValue.OfText("值"));
        Equal("值", variables.Get("合法_名稱1").ToText());

        Throws("variable_name", () => variables.Set("bad name", CtValue.OfText("x")));
        Throws("variable_name", () => variables.Set(new string('a', 51), CtValue.OfText("x")));
        Throws("variable_not_found", () => variables.Get("不存在"));
        Throws("variable_limit", () =>
        {
            VariableStore many = new();
            for (int index = 0; index < VariableStore.MaximumVariables; index++)
            {
                many.Set($"v{index}", CtValue.OfText("x"));
            }
            many.Set("oneTooMany", CtValue.OfText("x"));
        });
    }

    private static void TestConversions()
    {
        Equal("3.14", CtValue.OfNumber(3.14).ToText());
        Equal(42d, CtValue.OfText("42").ToNumber());
        Equal(true, CtValue.OfText("true").ToBool());
        Equal("[1,2]", CtValue.FromJsonNode(JsonNode.Parse("[1,2]")).ToText());
        Throws("type_error", () => CtValue.OfText("abc").ToNumber());
        Throws("type_error", () => CtValue.OfText("yes").ToBool());
        Throws("text_limit", () => CtValue.OfText(new string('a', 1024 * 1024 + 1)));
        Throws("list_limit", () => CtValue.OfList(Enumerable.Range(0, 10001)
            .Select(index => CtValue.OfNumber(index)).ToList()));
    }

    private static void TestConditions()
    {
        VariableStore variables = new();
        variables.Set("數量", CtValue.OfNumber(5));
        variables.Set("名稱", CtValue.OfText("公司WiFi"));
        ValueContext context = new(variables);
        FakeEnvironment environment = new();

        True(Evaluate(conditionNumber("greaterThan", 3), context, environment), "5 > 3");
        False(Evaluate(conditionNumber("greaterThan", 9), context, environment), "5 > 9");
        True(Evaluate(new JsonObject
        {
            ["left"] = new JsonObject { ["variable"] = "名稱" },
            ["operator"] = "contains",
            ["right"] = new JsonObject { ["literal"] = "WiFi" }
        }, context, environment), "contains");
        True(Evaluate(new JsonObject
        {
            ["left"] = new JsonObject { ["variable"] = "名稱" },
            ["operator"] = "startsWith",
            ["right"] = new JsonObject { ["literal"] = "公司" }
        }, context, environment), "startsWith");
        True(Evaluate(new JsonObject
        {
            ["left"] = new JsonObject { ["variable"] = "名稱" },
            ["operator"] = "regex",
            ["right"] = new JsonObject { ["literal"] = "^公司" }
        }, context, environment), "regex");
        True(Evaluate(new JsonObject
        {
            ["left"] = new JsonObject { ["literal"] = "" },
            ["operator"] = "isEmpty"
        }, context, environment), "isEmpty");
        True(Evaluate(new JsonObject
        {
            ["kind"] = "value",
            ["left"] = new JsonObject { ["literal"] = "10" },
            ["operator"] = "equals",
            ["right"] = new JsonObject { ["literal"] = 10 }
        }, context, environment), "numeric equality across text/number");
        Equal(true, ConditionEvaluator.TimeBetween("22:00", "06:00", DateTimeOffset.Parse(
            "2026-12-06T23:30:00+08:00")), "overnight range");
    }

    private static void TestComparisonTypeError()
    {
        ValueContext context = new(new VariableStore());
        FakeEnvironment environment = new();
        Throws("type_error", () => ConditionEvaluator.Evaluate(new JsonObject
        {
            ["left"] = new JsonObject { ["literal"] = "abc" },
            ["operator"] = "greaterThan",
            ["right"] = new JsonObject { ["literal"] = 5 }
        }, context, environment));
    }

    private static void TestInvalidRegex()
    {
        ValueContext context = new(new VariableStore());
        FakeEnvironment environment = new();
        Throws("regex_invalid", () => ConditionEvaluator.Evaluate(new JsonObject
        {
            ["left"] = new JsonObject { ["literal"] = "abc" },
            ["operator"] = "regex",
            ["right"] = new JsonObject { ["literal"] = "(" }
        }, context, environment));
    }

    private static void TestEmptyOnNumber()
    {
        ValueContext context = new(new VariableStore());
        FakeEnvironment environment = new();
        Throws("type_error", () => ConditionEvaluator.Evaluate(new JsonObject
        {
            ["left"] = new JsonObject { ["literal"] = 5 },
            ["operator"] = "isEmpty"
        }, context, environment));
    }

    private static void TestTextBlock()
    {
        VariableStore variables = new();
        variables.Set("名字", CtValue.OfText("小華"));
        ValueContext context = new(variables);
        CtValue value = Evaluate(RuleTypes.Text, new JsonObject
        {
            ["parts"] = new JsonArray(
                new JsonObject { ["literal"] = "你好，" },
                new JsonObject { ["variable"] = "名字" },
                new JsonObject { ["literal"] = "！" })
        }, context);
        Equal("你好，小華！", value.ToText());
    }

    private static void TestNumberBlock()
    {
        CtValue value = Evaluate(RuleTypes.Number, new JsonObject { ["value"] = "3.5" },
            new ValueContext(new VariableStore()));
        Equal(3.5d, value.ToNumber());
        Throws("type_error", () => Evaluate(RuleTypes.Number, new JsonObject
        {
            ["value"] = "abc"
        }, new ValueContext(new VariableStore())));
    }

    private static void TestListBlock()
    {
        CtValue lines = Evaluate(RuleTypes.List, new JsonObject
        {
            ["items"] = "甲\r\n乙\r\n丙"
        }, new ValueContext(new VariableStore()));
        Equal(3, lines.AsList().Count);
        CtValue json = Evaluate(RuleTypes.List, new JsonObject
        {
            ["items"] = """["a","b"]"""
        }, new ValueContext(new VariableStore()));
        Equal(2, json.AsList().Count);
        Throws("json_invalid", () => Evaluate(RuleTypes.List, new JsonObject
        {
            ["items"] = "[broken"
        }, new ValueContext(new VariableStore())));
    }

    private static void TestDictionaryBlock()
    {
        CtValue dictionary = Evaluate(RuleTypes.Dictionary, new JsonObject
        {
            ["json"] = """{"key":"value","n":2}"""
        }, new ValueContext(new VariableStore()));
        Equal(2, dictionary.AsDictionary().Count);
        Throws("json_invalid", () => Evaluate(RuleTypes.Dictionary, new JsonObject
        {
            ["json"] = "not json"
        }, new ValueContext(new VariableStore())));
    }

    private static void TestCollectionAccess()
    {
        VariableStore variables = new();
        variables.Set("清單", CtValue.FromJsonNode(JsonNode.Parse("""["a","b","c"]""" )));
        ValueContext context = new(variables);

        Equal("a", Evaluate(RuleTypes.GetItem, new JsonObject
        {
            ["list"] = new JsonObject { ["variable"] = "清單" },
            ["index"] = 1
        }, context).ToText());
        Equal("c", Evaluate(RuleTypes.GetItem, new JsonObject
        {
            ["list"] = new JsonObject { ["variable"] = "清單" },
            ["index"] = -1
        }, context).ToText());
        Equal(3d, Evaluate(RuleTypes.Count, new JsonObject
        {
            ["list"] = new JsonObject { ["variable"] = "清單" }
        }, context).ToNumber());
        Throws("index_out_of_range", () => Evaluate(RuleTypes.GetItem, new JsonObject
        {
            ["list"] = new JsonObject { ["variable"] = "清單" },
            ["index"] = 9
        }, context));

        variables.Set("字典", CtValue.FromJsonNode(JsonNode.Parse("""{"a":"1"}""")));
        Equal("1", Evaluate(RuleTypes.GetKey, new JsonObject
        {
            ["dictionary"] = new JsonObject { ["variable"] = "字典" },
            ["key"] = "a"
        }, context).ToText());
        Throws("key_not_found", () => Evaluate(RuleTypes.GetKey, new JsonObject
        {
            ["dictionary"] = new JsonObject { ["variable"] = "字典" },
            ["key"] = "missing"
        }, context));
    }

    private static void TestJsonChain()
    {
        VariableStore variables = new();
        ValueContext context = new(variables);
        CtValue parsed = Evaluate(RuleTypes.ParseJson, new JsonObject
        {
            ["text"] = """{"a":{"b":2}}"""
        }, context);
        variables.Set("資料", parsed);
        CtValue inner = Evaluate(RuleTypes.GetKey, new JsonObject
        {
            ["dictionary"] = new JsonObject { ["variable"] = "資料" },
            ["key"] = "a"
        }, context);
        variables.Set("內層", inner);
        Equal(2d, Evaluate(RuleTypes.GetKey, new JsonObject
        {
            ["dictionary"] = new JsonObject { ["variable"] = "內層" },
            ["key"] = "b"
        }, context).ToNumber());
        Throws("json_invalid", () => Evaluate(RuleTypes.ParseJson, new JsonObject
        {
            ["text"] = "{broken"
        }, context));
    }

    private static void TestRegex()
    {
        ValueContext context = new(new VariableStore());
        Equal("123", Evaluate(RuleTypes.RegexBlock, new JsonObject
        {
            ["text"] = "abc123def",
            ["pattern"] = "\\d+",
            ["mode"] = "first"
        }, context).ToText());
        CtValue all = Evaluate(RuleTypes.RegexBlock, new JsonObject
        {
            ["text"] = "a1 b22 c333",
            ["pattern"] = "\\d+",
            ["mode"] = "all"
        }, context);
        Equal(3, all.AsList().Count);
        Equal("a---c", Evaluate(RuleTypes.RegexBlock, new JsonObject
        {
            ["text"] = "a1b2c",
            ["pattern"] = "\\d|b",
            ["mode"] = "replace",
            ["replacement"] = "-"
        }, context).ToText());
        Throws("regex_invalid", () => Evaluate(RuleTypes.RegexBlock, new JsonObject
        {
            ["text"] = "x",
            ["pattern"] = "(",
            ["mode"] = "first"
        }, context));
    }

    private static void TestStringOperations()
    {
        ValueContext context = new(new VariableStore());
        Equal("a,b,c", Evaluate(RuleTypes.StringOp, new JsonObject
        {
            ["mode"] = "join",
            ["list"] = new JsonArray("a", "b", "c"),
            ["separator"] = ","
        }, context).ToText());
        Equal(3, Evaluate(RuleTypes.StringOp, new JsonObject
        {
            ["mode"] = "split",
            ["text"] = "a,b,c",
            ["separator"] = ","
        }, context).AsList().Count);
        Equal("abc", Evaluate(RuleTypes.StringOp, new JsonObject
        {
            ["mode"] = "trim",
            ["text"] = "  abc  "
        }, context).ToText());
        Equal("ABC", Evaluate(RuleTypes.StringOp, new JsonObject
        {
            ["mode"] = "case",
            ["text"] = "abc",
            ["casing"] = "upper"
        }, context).ToText());
        Equal(3d, Evaluate(RuleTypes.StringOp, new JsonObject
        {
            ["mode"] = "length",
            ["text"] = "abc"
        }, context).ToNumber());
        Equal("bcd", Evaluate(RuleTypes.StringOp, new JsonObject
        {
            ["mode"] = "substring",
            ["text"] = "abcdef",
            ["start"] = 2,
            ["length"] = 3
        }, context).ToText());
        Equal("xbcdef", Evaluate(RuleTypes.StringOp, new JsonObject
        {
            ["mode"] = "replace",
            ["text"] = "abcdef",
            ["find"] = "a",
            ["replacement"] = "x"
        }, context).ToText());
        Throws("substring_range", () => Evaluate(RuleTypes.StringOp, new JsonObject
        {
            ["mode"] = "substring",
            ["text"] = "abc",
            ["start"] = 5
        }, context));
    }

    private static void TestSetVariable()
    {
        VariableStore variables = new();
        ValueContext context = new(variables);
        StepDefinition setVar = new()
        {
            Id = "b1",
            Type = RuleTypes.SetVar,
            Params = new JsonObject
            {
                ["name"] = "問候",
                ["value"] = new JsonObject { ["literal"] = "早安" }
            }
        };
        DataBlockResult result = DataBlockEvaluator.Evaluate(setVar, context,
            new FakeEnvironment());
        False(result.ProducesOutput, "setVar has no output");
        Equal("早安", variables.Get("問候").ToText());

        ValueContext next = new(variables) { PreviousOutput = CtValue.OfText("早安") };
        Equal("早安", Evaluate(RuleTypes.Text, new JsonObject
        {
            ["parts"] = new JsonArray(new JsonObject { ["magic"] = "previousOutput" })
        }, next).ToText());
    }

    private static void TestMagicValues()
    {
        VariableStore variables = new();
        ValueContext loop = new(variables)
        {
            CurrentItem = CtValue.OfText("蘋果"),
            CurrentIndex = 3,
            MenuChoice = "選項B"
        };
        Equal("蘋果", ValueExpression.ResolveText(new JsonObject
        {
            ["magic"] = "item"
        }, loop));
        Equal("3", ValueExpression.ResolveText(new JsonObject { ["magic"] = "index" }, loop));
        Equal("選項B", ValueExpression.ResolveText(new JsonObject
        {
            ["magic"] = "menuChoice"
        }, loop));

        ValueContext outside = new(variables);
        Throws("variable_not_found", () => ValueExpression.ResolveText(new JsonObject
        {
            ["magic"] = "item"
        }, outside));
        Throws("variable_not_found", () => ValueExpression.ResolveText(new JsonObject
        {
            ["magic"] = "menuChoice"
        }, outside));
    }

    private static void TestEnvironmentConditions()
    {
        ValueContext context = new(new VariableStore());
        FakeEnvironment environment = new()
        {
            ExistingFolder = "D:\\工作",
            RunningProgram = "notepad.exe",
            Wifi = true,
            Ssid = "公司WiFi"
        };
        True(ConditionEvaluator.Evaluate(new JsonObject
        {
            ["kind"] = "env",
            ["env"] = "folderExists",
            ["path"] = new JsonObject { ["literal"] = "D:\\工作" }
        }, context, environment), "folderExists");
        True(ConditionEvaluator.Evaluate(new JsonObject
        {
            ["kind"] = "env",
            ["env"] = "programRunning",
            ["path"] = new JsonObject { ["literal"] = "notepad.exe" }
        }, context, environment), "programRunning");
        True(ConditionEvaluator.Evaluate(new JsonObject
        {
            ["kind"] = "env",
            ["env"] = "ssidConnected",
            ["ssid"] = new JsonObject { ["literal"] = "公司WiFi" }
        }, context, environment), "ssidConnected");
    }

    private static JsonObject conditionNumber(string operation, double right) => new()
    {
        ["left"] = new JsonObject { ["variable"] = "數量" },
        ["operator"] = operation,
        ["right"] = new JsonObject { ["literal"] = right }
    };

    private static bool Evaluate(JsonObject condition, ValueContext context,
        FakeEnvironment environment) =>
        ConditionEvaluator.Evaluate(condition, context, environment);

    private static CtValue Evaluate(string type, JsonObject parameters, ValueContext context) =>
        DataBlockEvaluator.Evaluate(new StepDefinition
        {
            Id = "b_test",
            Type = type,
            Params = parameters
        }, context, new FakeEnvironment()).Value;

    private static CtValue Evaluate(string type, JsonObject parameters) =>
        Evaluate(type, parameters, new ValueContext(new VariableStore()));

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine($"PASS  {name}");
        }
        catch (Exception exception)
        {
            Failures.Add($"{name}: {exception.Message}");
            Console.WriteLine($"FAIL  {name}: {exception.Message}");
        }
    }

    private static void Equal<T>(T expected, T actual, string? label = null)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException(
                $"{label ?? "value"}: expected <{expected}> but was <{actual}>");
        }
    }

    private static void True(bool condition, string label)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"{label}: expected true");
        }
    }

    private static void False(bool condition, string label)
    {
        if (condition)
        {
            throw new InvalidOperationException($"{label}: expected false");
        }
    }

    private static void Throws(string code, Action action)
    {
        try
        {
            action();
        }
        catch (CtValueException exception)
        {
            if (exception.Code != code)
            {
                throw new InvalidOperationException(
                    $"expected error code {code} but got {exception.Code}: {exception.Message}");
            }
            return;
        }
        throw new InvalidOperationException($"expected error code {code} but nothing was thrown");
    }

    private sealed class FakeEnvironment : IEnvironmentConditions
    {
        public string? ExistingFolder { get; init; }
        public string? RunningProgram { get; init; }
        public bool Wifi { get; init; }
        public string? Ssid { get; init; }

        public bool FolderExists(string path) =>
            ExistingFolder is not null && path == ExistingFolder;

        public bool FileExists(string path) => false;

        public bool ProgramRunning(string name) =>
            RunningProgram is not null &&
            string.Equals(Path.GetFileNameWithoutExtension(RunningProgram), name,
                StringComparison.OrdinalIgnoreCase);

        public bool WifiConnected() => Wifi;

        public bool SsidConnected(string ssid) => Ssid is not null && ssid == Ssid;
    }
}
