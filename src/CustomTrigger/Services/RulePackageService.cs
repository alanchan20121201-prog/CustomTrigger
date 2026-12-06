using System.Text.Json;
using System.Text.Json.Nodes;
using CustomTrigger.Infrastructure;
using CustomTrigger.Models;

namespace CustomTrigger.Services;

public sealed record RuleImportResult(IReadOnlyList<Rule> Rules, IReadOnlyList<string> Warnings,
    string? Error = null)
{
    public bool IsValid => Error is null;
}

/// <summary>
/// M4 local `.ctrule` export/import (DESIGN §21.8.3). Entirely offline: the file
/// is JSON on disk, nothing is uploaded, and imported rules are always disabled
/// with script consent cleared.
/// </summary>
public static class RulePackageService
{
    public const string FormatName = "CustomTrigger.Rules";
    public const int FormatVersion = 1;

    public static string Export(IReadOnlyList<Rule> rules)
    {
        JsonArray array = [];
        foreach (Rule rule in rules)
        {
            array.Add(JsonSerializer.SerializeToNode(rule, JsonDefaults.Options));
        }
        JsonObject root = new()
        {
            ["format"] = FormatName,
            ["formatVersion"] = FormatVersion,
            ["app"] = "CustomTrigger 1.2",
            ["exportedAt"] = DateTimeOffset.Now.ToString("O"),
            ["rules"] = array
        };
        return root.ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
    }

    public static RuleImportResult Import(string json)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return Invalid("檔案不是有效的 JSON。");
        }
        if (node is not JsonObject root)
        {
            return Invalid("檔案格式不是 .ctrule。");
        }
        if (!string.Equals(root["format"]?.ToString(), FormatName, StringComparison.Ordinal))
        {
            return Invalid("這不是 CustomTrigger 的 .ctrule 檔。");
        }
        int version = 0;
        _ = int.TryParse(root["formatVersion"]?.ToString(), out version);
        if (version != FormatVersion)
        {
            return Invalid($"不支援的檔案版本：{version}；目前支援 {FormatVersion}。");
        }
        if (root["rules"] is not JsonArray array)
        {
            return Invalid("檔案裡沒有捷徑。");
        }

        List<Rule> rules = [];
        List<string> warnings = [];
        string stamp = DateTimeOffset.Now.ToString("yyyyMMdd_HHmmss");
        int sequence = 0;
        foreach (JsonNode? item in array)
        {
            if (item is null)
            {
                continue;
            }
            Rule? rule;
            try
            {
                rule = item.Deserialize<Rule>(JsonDefaults.Options);
            }
            catch (JsonException)
            {
                warnings.Add("有一條捷徑格式錯誤，已跳過。");
                continue;
            }
            if (rule is null)
            {
                continue;
            }
            Rule imported = rule.Clone();
            imported.Id = $"r_{stamp}_{sequence++:D2}";
            imported.Enabled = false;
            imported.ScriptConsent = false;
            imported.LastRunAt = null;
            imported.LastResult = null;
            imported.ExpiredAt = null;
            imported.CreatedAt = DateTimeOffset.Now;
            imported.UpdatedAt = DateTimeOffset.Now;
            ResetBlockIds(imported.Blocks);
            if (imported.Blocks.Any(block => block.Type == RuleTypes.Script))
            {
                warnings.Add($"「{imported.Name}」含腳本：匯入後為停用，需重新勾選同意才能執行。");
            }
            rules.Add(imported);
        }
        if (rules.Count == 0)
        {
            return Invalid("檔案裡沒有可匯入的捷徑。");
        }
        return new RuleImportResult(rules, warnings);
    }

    private static void ResetBlockIds(List<StepDefinition> blocks)
    {
        foreach (StepDefinition block in blocks)
        {
            block.Id = $"b_{Guid.NewGuid():N}"[..10];
            ResetBlockIds(block.Body);
            ResetBlockIds(block.Then);
            ResetBlockIds(block.Else);
            foreach (ElseIfBranch branch in block.ElseIf)
            {
                ResetBlockIds(branch.Body);
            }
            foreach (MenuBranch branch in block.Branches)
            {
                ResetBlockIds(branch.Body);
            }
        }
    }

    private static RuleImportResult Invalid(string error) => new([], [], error);
}
