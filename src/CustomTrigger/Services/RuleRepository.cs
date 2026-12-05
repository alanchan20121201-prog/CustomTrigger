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
            root = JsonNode.Parse(text) as JsonObject ??
                   throw new JsonException("rules.json 不是 JSON 物件。");
        }
        catch (Exception exception) when (exception is JsonException or IOException or
                                               UnauthorizedAccessException)
        {
            RulesDocument fallback = _store.LoadOrCreate(_paths.RulesFile, CreateDefaultDocument,
                out notice);
            return new RuleLoadResult(fallback, notice, false, null);
        }

        int schemaVersion = ReadVersion(root);
        bool migrated = schemaVersion < 3 || ContainsLegacyCollections(root);
        string? migrationBackup = null;
        if (migrated)
        {
            migrationBackup = BackupForMigration(schemaVersion);
            NormalizeMigration(root, schemaVersion);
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
            RulesDocument fallback = _store.LoadOrCreate(_paths.RulesFile, CreateDefaultDocument,
                out notice);
            return new RuleLoadResult(fallback, notice, false, null);
        }

        normalized.SchemaVersion = 3;
        normalized.Version = 3;
        normalized.Rules ??= [];
        if (migrated)
        {
            _store.Save(_paths.RulesFile, normalized, createBackup: false);
        }
        return new RuleLoadResult(normalized, notice, migrated, migrationBackup);
    }

    public void Save(RulesDocument document)
    {
        document.SchemaVersion = 3;
        document.Version = 3;
        _store.Save(_paths.RulesFile, document);
    }

    public void SaveStartupDocument(RulesDocument document) => Save(document);

    public static RulesDocument CreateDefaultDocument() => new()
    {
        SchemaVersion = 3,
        Version = 3,
        Rules = []
    };

    public static string? RestoreMigrationBackup(AppPaths paths, string backupPath)
    {
        if (!File.Exists(backupPath))
        {
            throw new FileNotFoundException("找不到 v2 遷移備份。", backupPath);
        }
        paths.EnsureDirectories();
        string beforeRestore = Path.Combine(paths.BackupsDirectory,
            $"rules.v3.before-restore-{DateTime.Now:yyyyMMdd-HHmmssfff}.json");
        if (File.Exists(paths.RulesFile))
        {
            File.Copy(paths.RulesFile, beforeRestore, overwrite: false);
        }
        File.Copy(backupPath, paths.RulesFile, overwrite: true);
        return File.Exists(beforeRestore) ? beforeRestore : null;
    }

    public static RulesDocument MigrateJsonForTest(string json)
    {
        JsonObject root = JsonNode.Parse(json)?.AsObject() ??
                          throw new JsonException("rules.json 不是 JSON 物件。");
        int version = ReadVersion(root);
        NormalizeMigration(root, version);
        return JsonSerializer.Deserialize<RulesDocument>(
                   root.ToJsonString(JsonDefaults.Options), JsonDefaults.Options) ??
               CreateDefaultDocument();
    }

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

    private static bool ContainsLegacyCollections(JsonObject root) =>
        root["rules"] is JsonArray rules && rules.OfType<JsonObject>().Any(rule =>
            rule.ContainsKey("steps") || rule.ContainsKey("actions"));

    private static void NormalizeMigration(JsonObject root, int sourceVersion)
    {
        root["schemaVersion"] = 3;
        root["version"] = 3;
        if (root["rules"] is not JsonArray rules)
        {
            root["rules"] = new JsonArray();
            return;
        }

        int ruleIndex = 0;
        foreach (JsonObject rule in rules.OfType<JsonObject>())
        {
            ruleIndex++;
            string sourceField = rule.ContainsKey("blocks") ? "blocks" :
                rule.ContainsKey("steps") ? "steps" : "actions";
            JsonArray blocks = rule[sourceField] is JsonArray source
                ? MigrateSequence(source)
                : [];
            rule["blocks"] = blocks;
            rule.Remove("steps");
            rule.Remove("actions");
            rule["id"] = rule["id"]?.ToString() ?? $"r_migrated_{ruleIndex:000}";
            rule["name"] = rule["name"]?.ToString() ?? $"舊捷徑 {ruleIndex}";
            rule["icon"] = rule["icon"]?.ToString() ?? "bolt";
            rule["enabled"] ??= true;
            rule["createdAt"] ??= "2000-01-01T00:00:00+00:00";
            rule["updatedAt"] ??= "2000-01-01T00:00:00+00:00";
            rule["trigger"] ??= new JsonObject
            {
                ["type"] = RuleTypes.Usb,
                ["params"] = new JsonObject(),
                ["cooldownSeconds"] = 30
            };
            rule["lastRunAt"] ??= null;
            rule["lastResult"] ??= null;
        }
    }

    private static JsonArray MigrateSequence(JsonArray source)
    {
        JsonArray result = [];
        int index = 0;
        foreach (JsonObject sourceBlock in source.OfType<JsonObject>())
        {
            index++;
            string sourceField = sourceBlock.ContainsKey("blocks") ? "blocks" :
                sourceBlock.ContainsKey("steps") ? "steps" :
                sourceBlock.ContainsKey("body") ? "body" :
                sourceBlock.ContainsKey("actions") ? "actions" : "";
            JsonObject block = new()
            {
                ["id"] = sourceBlock["id"]?.ToString() ?? $"b_migrated_{index:000}",
                ["type"] = sourceBlock["type"]?.ToString() ?? RuleTypes.Notify,
                ["params"] = sourceBlock["params"]?.DeepClone() ?? new JsonObject(),
                ["onError"] = sourceBlock["onError"]?.ToString() == OnErrorPolicies.Continue
                    ? OnErrorPolicies.Continue
                    : OnErrorPolicies.Stop
            };
            if (sourceBlock["confirm"] is not null)
            {
                block["confirm"] = sourceBlock["confirm"]!.DeepClone();
            }
            foreach (string collection in new[] { "body", "then", "else" })
            {
                if (sourceBlock[collection] is JsonArray nested)
                {
                    block[collection] = MigrateSequence(nested);
                }
            }
            if (sourceBlock["elseIf"] is JsonArray elseIf)
            {
                block["elseIf"] = MigrateElseIf(elseIf);
            }
            if (sourceBlock["branches"] is JsonArray branches)
            {
                block["branches"] = MigrateBranches(branches);
            }
            result.Add(block);
        }
        return result;
    }

    private static JsonArray MigrateElseIf(JsonArray source)
    {
        JsonArray result = [];
        foreach (JsonObject branch in source.OfType<JsonObject>())
        {
            JsonArray body = branch["body"] is JsonArray nested
                ? MigrateSequence(nested)
                : branch["actions"] is JsonArray actions ? MigrateSequence(actions) : [];
            result.Add(new JsonObject
            {
                ["params"] = branch["params"]?.DeepClone() ?? new JsonObject(),
                ["body"] = body
            });
        }
        return result;
    }

    private static JsonArray MigrateBranches(JsonArray source)
    {
        JsonArray result = [];
        foreach (JsonObject branch in source.OfType<JsonObject>())
        {
            JsonArray body = branch["body"] is JsonArray nested
                ? MigrateSequence(nested)
                : branch["actions"] is JsonArray actions ? MigrateSequence(actions) : [];
            result.Add(new JsonObject
            {
                ["text"] = branch["text"]?.ToString() ?? "",
                ["body"] = body
            });
        }
        return result;
    }

    private string BackupForMigration(int schemaVersion)
    {
        Directory.CreateDirectory(_paths.BackupsDirectory);
        string sourceLabel = schemaVersion <= 1 ? "v1" : "v2";
        string destination = UniqueBackupPath(Path.Combine(_paths.BackupsDirectory,
            $"rules.{sourceLabel}.bak-{DateTime.Now:yyyyMMdd-HHmmssfff}.json"));
        File.Copy(_paths.RulesFile, destination, overwrite: false);
        return destination;
    }

    private static string UniqueBackupPath(string path)
    {
        if (!File.Exists(path))
        {
            return path;
        }
        string directory = Path.GetDirectoryName(path)!;
        string name = Path.GetFileNameWithoutExtension(path);
        string extension = Path.GetExtension(path);
        for (int index = 1; ; index++)
        {
            string candidate = Path.Combine(directory, $"{name}-{index}{extension}");
            if (!File.Exists(candidate))
            {
                return candidate;
            }
        }
    }
}
