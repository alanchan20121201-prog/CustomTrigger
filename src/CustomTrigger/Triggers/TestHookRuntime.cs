using System.Text.Json.Nodes;
using CustomTrigger.Execution;
using CustomTrigger.Infrastructure;
using CustomTrigger.Models;

namespace CustomTrigger.Triggers;

internal static class TestHookRuntime
{
    public static IDisposable? TryStart(AppPaths paths, TriggerRouter router)
    {
#if DEBUG
        if (!paths.TestHooksEnabled)
        {
            return null;
        }
        TestEventPoller poller = new(router);
        poller.Start();
        return poller;
#else
        _ = paths;
        _ = router;
        return null;
#endif
    }

    public static void ApplyConfig(AppPaths paths, SettingsModel settings)
    {
#if DEBUG
        if (string.IsNullOrWhiteSpace(paths.TestConfigFile) ||
            !File.Exists(paths.TestConfigFile))
        {
            return;
        }
        try
        {
            JsonObject config = JsonNode.Parse(File.ReadAllText(paths.TestConfigFile))?.AsObject() ??
                                new JsonObject();
            settings.RunLimitMinutes = ReadInt(config, "runLimitMinutes", settings.RunLimitMinutes);
            settings.BlockLimit = ReadInt(config, "blockLimit", settings.BlockLimit);
            settings.MaxParallelRunning = Math.Clamp(
                ReadInt(config, "maxParallelRunning", settings.MaxParallelRunning), 1, 5);
            settings.MaxParallelWaiting = Math.Clamp(
                ReadInt(config, "maxParallelWaiting", settings.MaxParallelWaiting), 0, 20);
            settings.QueueLimit = Math.Clamp(ReadInt(config, "queueLimit", settings.QueueLimit), 0, 20);
        }
        catch (Exception exception) when (exception is IOException or
                                              System.Text.Json.JsonException)
        {
        }
#else
        _ = paths;
        _ = settings;
#endif
    }

    private static int ReadInt(JsonObject config, string name, int fallback)
    {
        try
        {
            return config[name]?.GetValue<int>() ?? fallback;
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException)
        {
            return fallback;
        }
    }

#if DEBUG
    private sealed class TestEventPoller : IDisposable
    {
        private readonly TriggerRouter _router;
        private readonly System.Threading.Timer _timer;
        private readonly string _directory = Path.Combine(Path.GetTempPath(),
            "CustomTrigger-test-events");
        private readonly SemaphoreSlim _gate = new(1, 1);

        public TestEventPoller(TriggerRouter router)
        {
            _router = router;
            _timer = new Timer(_ => _ = PollAsync(), null, Timeout.Infinite, Timeout.Infinite);
            Directory.CreateDirectory(_directory);
        }

        public void Start() => _timer.Change(TimeSpan.Zero, TimeSpan.FromMilliseconds(250));

        public void Dispose()
        {
            _timer.Dispose();
            _gate.Dispose();
        }

        private async Task PollAsync()
        {
            if (!await _gate.WaitAsync(0).ConfigureAwait(false))
            {
                return;
            }
            try
            {
                foreach (string path in Directory.EnumerateFiles(_directory, "*.json")
                             .OrderBy(File.GetCreationTimeUtc))
                {
                    try
                    {
                        JsonObject root = JsonNode.Parse(File.ReadAllText(path))?.AsObject() ??
                                          throw new System.Text.Json.JsonException();
                        string type = root["type"]?.ToString() ?? "";
                        JsonObject payload = root["payload"] is JsonObject source
                            ? (JsonObject)source.DeepClone()
                            : new JsonObject();
                        if (!TryMap(type, out string triggerType, out JsonObject data,
                                out bool skipped, out string? reason))
                        {
                            throw new System.Text.Json.JsonException("Unknown test event.");
                        }
                        foreach ((string key, JsonNode? value) in payload)
                        {
                            data[key] = value?.DeepClone();
                        }
                        await _router.DispatchAsync(new TriggerEvent
                        {
                            TriggerType = triggerType,
                            Source = type,
                            DeduplicationKey = $"{type}|{File.GetCreationTimeUtc(path):O}",
                            Data = data,
                            IsSkipped = skipped,
                            SkipReason = reason
                        }).ConfigureAwait(false);
                        File.Move(path, path + ".done", overwrite: true);
                    }
                    catch (Exception exception) when (exception is IOException or
                                                          System.Text.Json.JsonException)
                    {
                        File.Move(path, path + ".error", overwrite: true);
                    }
                }
            }
            finally
            {
                _gate.Release();
            }
        }

        private static bool TryMap(string type, out string triggerType, out JsonObject data,
            out bool skipped, out string? reason)
        {
            triggerType = type switch
            {
                "processStart" or "processStop" => type,
                "boot" => RuleTypes.Boot,
                "idleStart" or "idleEnd" => RuleTypes.Idle,
                "lock" or "unlock" => RuleTypes.SessionLock,
                "audioConnect" or "audioDisconnect" => RuleTypes.AudioDevice,
                "powerAc" or "powerBattery" => RuleTypes.PowerSource,
                "folder" => RuleTypes.FolderChange,
                _ => ""
            };
            data = new JsonObject
            {
                ["phase"] = type == "idleStart" ? "idle" : type == "idleEnd" ? "active" : null,
                ["state"] = type == "lock" ? "locked" : type == "unlock" ? "unlocked" : null,
                ["transition"] = type == "audioConnect" ? "connect" :
                    type == "audioDisconnect" ? "disconnect" : null,
                ["source"] = type == "powerAc" ? "ac" : type == "powerBattery" ? "battery" : null,
                ["event"] = type == "folder" ? "changed" : null,
                ["deviceId"] = type == "audioConnect" ? "test-device" : null
            };
            skipped = false;
            reason = null;
            return triggerType.Length > 0;
        }
    }
#endif
}
