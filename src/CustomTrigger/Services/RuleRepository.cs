using System.Text.Json;
using System.Text.Json.Nodes;
using CustomTrigger.Infrastructure;
using CustomTrigger.Models;

namespace CustomTrigger.Services;

public sealed record RuleLoadResult(
    RulesDocument Document,
    LoadNotice? Notice,
    bool Migrated,
    string? MigrationBackupPath);

public sealed class RuleRepository
{
    private readonly AppPaths _paths;
    private readonly AtomicJsonStore _store;

    public RuleRepository(AppPaths paths)
    {
        _paths = paths;
        _store = new AtomicJsonStore { BackupsDirectory = paths.BackupsDirectory };
    }

    public RuleLoadResult Load()
    {
        _paths.EnsureDirectories();
        if (!File.Exists(_paths.RulesFile))
        {
            RulesDocument empty = CreateDefaultDocument();
            _store.Save(_paths.RulesFile, empty);
            return new RuleLoadResult(empty, null, false, null);
        }

        LoadNotice? notice = null;
        JsonObject root;
        try
        {
            string text = AtomicJsonStore.ReadUtf8(_paths.RulesFile);
            root = JsonNode.Parse(text) as JsonObject ?? throw new JsonException("rules.json 不是 JSON 物件。");
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            RulesDocument fallback = _store.LoadOrCreate(_paths.RulesFile, CreateDefaultDocument, out notice);
            return new RuleLoadResult(fallback, notice, false, null);
        }

        int schemaVersion = ReadVersion(root);
        bool hasLegacyActions = root["rules"] is JsonArray rules
                                && rules.OfType<JsonObject>().Any(rule => rule.ContainsKey("actions"));
        bool migrated = schemaVersion < 2 || hasLegacyActions;
        string? migrationBackup = null;
        if (migrated)
        {
            migrationBackup = BackupForMigration();
            NormalizeLegacy(root);
        }

        RulesDocument normalized;
        try
        {
            normalized = JsonSerializer.Deserialize<RulesDocument>(
                             root.ToJsonString(JsonDefaults.Options), JsonDefaults.Options)
                         ?? CreateDefaultDocument();
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            RulesDocument fallback = _store.LoadOrCreate(_paths.RulesFile, CreateDefaultDocument, out notice);
            return new RuleLoadResult(fallback, notice, false, null);
        }

        normalized.SchemaVersion = 2;
        normalized.Version = 2;
        normalized.Rules ??= [];
        if (migrated)
        {
            _store.Save(_paths.RulesFile, normalized, createBackup: false);
        }

        return new RuleLoadResult(normalized, notice, migrated, migrationBackup);
    }

    public void Save(RulesDocument document)
    {
        document.SchemaVersion = 2;
        document.Version = 2;
        _store.Save(_paths.RulesFile, document);
    }

    public static RulesDocument CreateDefaultDocument() => new()
    {
        SchemaVersion = 2,
        Version = 2,
        Rules = []
    };

    private static int ReadVersion(JsonObject root)
    {
        JsonNode? versionNode = root["schemaVersion"] ?? root["version"];
        if (versionNode is null)
        {
            return 1;
        }

        try
        {
            return versionNode.GetValueKind() is JsonValueKind.Number
                ? versionNode.GetValue<int>()
                : int.TryParse(versionNode.ToString(), out int parsed) ? parsed : 1;
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException)
        {
            return 1;
        }
    }

    private static void NormalizeLegacy(JsonObject root)
    {
        root["schemaVersion"] = 2;
        root["version"] = 2;
        if (root["rules"] is not JsonArray rules)
        {
            root["rules"] = new JsonArray();
            return;
        }

        int ruleIndex = 0;
        foreach (JsonObject rule in rules.OfType<JsonObject>())
        {
            ruleIndex++;
            JsonArray? source = rule["steps"] as JsonArray ?? rule["actions"] as JsonArray;
            JsonArray steps = [];
            int stepIndex = 0;
            if (source is not null)
            {
                foreach (JsonObject sourceStep in source.OfType<JsonObject>())
                {
                    stepIndex++;
                    string type = sourceStep["type"]?.ToString() ?? RuleTypes.Notify;
                    JsonObject step = new()
                    {
                        ["id"] = sourceStep["id"]?.ToString() ?? $"s{stepIndex}",
                        ["type"] = type,
                        ["params"] = sourceStep["params"]?.DeepClone() ?? new JsonObject(),
                        ["onError"] = sourceStep["onError"]?.ToString() == OnErrorPolicies.Continue
                            ? OnErrorPolicies.Continue
                            : OnErrorPolicies.Stop
                    };
                    if (sourceStep["confirm"] is not null)
                    {
                        step["confirm"] = sourceStep["confirm"]!.DeepClone();
                    }
                    steps.Add(step);
                }
            }

            rule["steps"] = steps;
            rule.Remove("actions");
            rule["id"] = rule["id"]?.ToString() ?? $"r_migrated_{ruleIndex:000}";
            rule["name"] = rule["name"]?.ToString() ?? $"舊捷徑 {ruleIndex}";
            rule["icon"] = rule["icon"]?.ToString() ?? "bolt";
            rule["enabled"] ??= true;
            rule["trigger"] ??= new JsonObject
            {
                ["type"] = RuleTypes.Usb,
                ["params"] = new JsonObject(),
                ["cooldownSeconds"] = 30
            };
        }
    }

    private string BackupForMigration()
    {
        Directory.CreateDirectory(_paths.BackupsDirectory);
        string destination = Path.Combine(_paths.BackupsDirectory,
            $"rules.json.migrated-before-{DateTime.Now:yyyyMMdd-HHmmssfff}.json");
        File.Copy(_paths.RulesFile, destination, overwrite: false);
        return destination;
    }
}
