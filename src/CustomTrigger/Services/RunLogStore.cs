using System.Text;
using System.Text.Json;
using CustomTrigger.Infrastructure;
using CustomTrigger.Models;

namespace CustomTrigger.Services;

public sealed class RunLogStore
{
    private const long RotationBytes = 5L * 1024 * 1024;
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private readonly AppPaths _paths;
    private readonly SettingsModel _settings;
    private readonly object _writeLock = new();

    public RunLogStore(AppPaths paths, SettingsModel settings)
    {
        _paths = paths;
        _settings = settings;
    }

    public void Append(RunRecord record)
    {
        lock (_writeLock)
        {
            _paths.EnsureDirectories();
            DateTime now = DateTime.Now;
            if (record.Ts is null && _settings.LogTimestamp)
            {
                record.Ts = new DateTimeOffset(now);
            }
            if (!_settings.LogTimestamp)
            {
                record.Ts = null;
            }

            string path = GetCurrentLogPath(now);
            RotateIfNeeded(path);
            RunRecord logRecord = JsonSerializer.Deserialize<RunRecord>(
                JsonSerializer.Serialize(record, JsonDefaults.LineOptions),
                JsonDefaults.LineOptions) ?? throw new InvalidOperationException(
                "Run record could not be prepared for logging.");
            foreach (StepRunRecord step in logRecord.Steps)
            {
                if (step.Output is not null)
                {
                    step.Output = PrivacyMasker.RedactOutputForLog(step.Type, step.Output);
                }
            }
            string line = JsonSerializer.Serialize(logRecord, JsonDefaults.LineOptions);
            using FileStream stream = new(path, FileMode.Append, FileAccess.Write, FileShare.Read, 4096,
                FileOptions.WriteThrough);
            using StreamWriter writer = new(stream, Utf8NoBom, 4096, leaveOpen: true);
            writer.WriteLine(line);
            writer.Flush();
            stream.Flush(flushToDisk: true);
            CleanupOldLogs(now);
        }
    }

    public void AppendShutdown(string reason)
    {
        Append(new RunRecord
        {
            RunId = $"shutdown_{Guid.NewGuid():N}",
            Trigger = "system",
            Source = "shutdown",
            Result = RunResults.Skipped,
            ShutdownReason = reason
        });
    }

    public IReadOnlyList<RunRecord> ReadRecent(int limit)
    {
        lock (_writeLock)
        {
            if (!Directory.Exists(_paths.LogsDirectory))
            {
                return [];
            }

            List<RunRecord> records = [];
            foreach (string file in Directory.EnumerateFiles(_paths.LogsDirectory, "*")
                         .Where(file => file.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) ||
                                        Path.GetFileName(file).StartsWith("trigger.", StringComparison.OrdinalIgnoreCase))
                         .OrderByDescending(File.GetLastWriteTimeUtc))
            {
                foreach (string line in File.ReadLines(file, Utf8NoBom))
                {
                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }
                    try
                    {
                        RunRecord? record = JsonSerializer.Deserialize<RunRecord>(line, JsonDefaults.LineOptions);
                        if (record is not null)
                        {
                            records.Add(record);
                        }
                    }
                    catch (JsonException)
                    {
                        // A half-written tail or manually edited line must not break history.
                    }
                }
            }

            return records.OrderByDescending(record => record.Ts ?? DateTimeOffset.MinValue)
                .Take(limit)
                .ToList();
        }
    }

    public bool HasMissed(string ruleId, DateOnly date, string time)
    {
        string scheduledPrefix = $"{date:yyyy-MM-dd}T{time}";
        return ReadAllRecords().Any(record =>
            record.RuleId == ruleId &&
            record.Result == RunResults.Missed &&
            record.ScheduledAt?.StartsWith(scheduledPrefix, StringComparison.Ordinal) == true);
    }

    public bool HasTimeRun(string ruleId, DateOnly date, string time)
    {
        string scheduledPrefix = $"{date:yyyy-MM-dd}T{time}";
        return ReadAllRecords().Any(record =>
            record.RuleId == ruleId &&
            record.Trigger == RuleTypes.Time &&
            record.Result is RunResults.Ok or RunResults.Partial or RunResults.Failed &&
            record.ScheduledAt?.StartsWith(scheduledPrefix, StringComparison.Ordinal) == true);
    }

    public string CurrentLogLocation => _paths.LogFileOverride ?? GetCurrentLogPath(DateTime.Now);

    private string GetCurrentLogPath(DateTime now)
    {
        if (!string.IsNullOrWhiteSpace(_paths.LogFileOverride))
        {
            return _paths.LogFileOverride;
        }
        return Path.Combine(_paths.LogsDirectory, $"{now:yyyy-MM}.jsonl");
    }

    private IReadOnlyList<RunRecord> ReadAllRecords()
    {
        lock (_writeLock)
        {
            if (!Directory.Exists(_paths.LogsDirectory))
            {
                return [];
            }

            List<RunRecord> records = [];
            foreach (string file in Directory.EnumerateFiles(_paths.LogsDirectory, "*")
                         .Where(file => file.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) ||
                                        Path.GetFileName(file).StartsWith("trigger.", StringComparison.OrdinalIgnoreCase)))
            {
                foreach (string line in File.ReadLines(file, Utf8NoBom))
                {
                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }
                    try
                    {
                        RunRecord? record = JsonSerializer.Deserialize<RunRecord>(line, JsonDefaults.LineOptions);
                        if (record is not null)
                        {
                            records.Add(record);
                        }
                    }
                    catch (JsonException)
                    {
                    }
                }
            }
            return records;
        }
    }

    private void RotateIfNeeded(string path)
    {
        if (!File.Exists(path) || new FileInfo(path).Length < RotationBytes)
        {
            return;
        }

        string directory = Path.GetDirectoryName(path)!;
        for (int index = 3; index >= 1; index--)
        {
            string source = Path.Combine(directory, $"trigger.{index}.log");
            if (index == 3)
            {
                if (File.Exists(source))
                {
                    File.Delete(source);
                }
                continue;
            }

            string destination = Path.Combine(directory, $"trigger.{index + 1}.log");
            if (File.Exists(source))
            {
                File.Move(source, destination, true);
            }
        }
        File.Move(path, Path.Combine(directory, "trigger.1.log"), true);
    }

    private void CleanupOldLogs(DateTime now)
    {
        DateTime threshold = now.Date.AddDays(-_settings.LogRetentionDays);
        foreach (string file in Directory.EnumerateFiles(_paths.LogsDirectory, "*")
                     .Where(file => file.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) ||
                                    Path.GetFileName(file).StartsWith("trigger.", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                if (File.GetLastWriteTime(file) < threshold)
                {
                    File.Delete(file);
                }
            }
            catch (IOException)
            {
                // Logging must remain usable even if a file is briefly locked.
            }
        }
    }
}
