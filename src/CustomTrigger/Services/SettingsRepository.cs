using System.Text.Json;
using System.Text.Json.Nodes;
using CustomTrigger.Infrastructure;
using CustomTrigger.Models;

namespace CustomTrigger.Services;

public sealed record SettingsLoadResult(SettingsModel Settings, LoadNotice? Notice, bool Migrated);

public sealed class SettingsRepository
{
    private readonly AppPaths _paths;
    private readonly AtomicJsonStore _store;

    public SettingsRepository(AppPaths paths)
    {
        _paths = paths;
        _store = new AtomicJsonStore { BackupsDirectory = paths.BackupsDirectory };
    }

    public SettingsLoadResult Load()
    {
        _paths.EnsureDirectories();
        if (!File.Exists(_paths.SettingsFile))
        {
            SettingsModel defaults = new();
            _store.Save(_paths.SettingsFile, defaults);
            return new SettingsLoadResult(defaults, null, false);
        }

        LoadNotice? notice = null;
        try
        {
            string text = AtomicJsonStore.ReadUtf8(_paths.SettingsFile);
            JsonObject root = JsonNode.Parse(text) as JsonObject ?? throw new JsonException("設定不是 JSON 物件。");
            bool migrated = false;
            bool? legacyConfirm = null;
            if (root["confirmLockAndMute"] is JsonNode legacyNode)
            {
                legacyConfirm = legacyNode.GetValue<bool>();
                root.Remove("confirmLockAndMute");
                migrated = true;
            }

            int version = ReadVersion(root);
            if (version < 2)
            {
                root["schemaVersion"] = 2;
                root["version"] = 2;
                migrated = true;
            }
            if (legacyConfirm.HasValue)
            {
                root["confirmLock"] ??= legacyConfirm.Value;
                root["confirmMute"] ??= legacyConfirm.Value;
            }

            SettingsModel model = JsonSerializer.Deserialize<SettingsModel>(
                                      root.ToJsonString(JsonDefaults.Options), JsonDefaults.Options)
                                  ?? new SettingsModel();
            ApplyBounds(model);
            if (migrated)
            {
                _store.Save(_paths.SettingsFile, model);
            }
            return new SettingsLoadResult(model, null, migrated);
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException
                                              or InvalidOperationException)
        {
            SettingsModel model = _store.LoadOrCreate(_paths.SettingsFile, () => new SettingsModel(), out notice);
            ApplyBounds(model);
            return new SettingsLoadResult(model, notice, false);
        }
    }

    public void Save(SettingsModel settings)
    {
        ApplyBounds(settings);
        settings.SchemaVersion = 2;
        settings.Version = 2;
        _store.Save(_paths.SettingsFile, settings);
    }

    private static int ReadVersion(JsonObject root)
    {
        JsonNode? value = root["schemaVersion"] ?? root["version"];
        if (value is null)
        {
            return 1;
        }

        return value.GetValueKind() is JsonValueKind.Number
            ? value.GetValue<int>()
            : int.TryParse(value.ToString(), out int parsed) ? parsed : 1;
    }

    private static void ApplyBounds(SettingsModel settings)
    {
        settings.SchemaVersion = 2;
        settings.Version = 2;
        settings.LogRetentionDays = Math.Clamp(settings.LogRetentionDays, 1, 3650);
        settings.HistoryLimit = Math.Clamp(settings.HistoryLimit, 20, 5000);
        settings.LogLevel = string.IsNullOrWhiteSpace(settings.LogLevel) ? "normal" : settings.LogLevel;
    }
}
