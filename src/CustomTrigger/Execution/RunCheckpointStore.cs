using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CustomTrigger.Infrastructure;
using CustomTrigger.Models;

namespace CustomTrigger.Execution;

public sealed class CheckpointFrame
{
    public string SequenceKind { get; set; } = "root";
    public string? ParentBlockId { get; set; }
    public int BranchIndex { get; set; } = -1;
    public int Index { get; set; }
    public int Iteration { get; set; }
    public int Remaining { get; set; }
    public string? CurrentItem { get; set; }
}

public sealed class RunCheckpoint
{
    public string RunId { get; set; } = "";
    public string RuleId { get; set; } = "";
    public string RuleName { get; set; } = "";
    public string RuleHash { get; set; } = "";
    public string State { get; set; } = "queued";
    public List<CheckpointFrame> Stack { get; set; } = [];
    public string? WaitingBlockId { get; set; }
    public DateTimeOffset? DueAtUtc { get; set; }
    public int CompletedBlocks { get; set; }
    public int ExecutedBlocks { get; set; }
    public int ResumeCount { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public string TriggerType { get; set; } = "";
    public string Source { get; set; } = "";
    public string? ScheduledAt { get; set; }
    public DateTimeOffset? DiscoveredAt { get; set; }
    public bool Late { get; set; }
    public List<StepRunRecord> CompletedSteps { get; set; } = [];

    /// <summary>v1.3: trigger-time output snapshot; resume never re-queries the system.</summary>
    public JsonObject? TriggerOutputs { get; set; } = new();
}

public static class RuleHash
{
    public static string Compute(Rule rule)
    {
        Rule stable = rule.Clone();
        stable.LastRunAt = null;
        stable.LastResult = null;
        stable.ExpiredAt = null;
        string json = JsonSerializer.Serialize(stable, JsonDefaults.Options);
        return "sha256:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)))
            .ToLowerInvariant();
    }
}

public sealed class RunCheckpointStore
{
    private readonly AppPaths _paths;
    private readonly AtomicJsonStore _store;

    public RunCheckpointStore(AppPaths paths)
    {
        _paths = paths;
        _paths.EnsureDirectories();
        _store = new AtomicJsonStore { BackupsDirectory = paths.BackupsDirectory };
        Cleanup();
    }

    public string Directory => _paths.RunsDirectory;

    public string PathFor(string runId) =>
        Path.Combine(_paths.RunsDirectory, $"{Sanitize(runId)}.json");

    public void Save(RunCheckpoint checkpoint)
    {
        string path = PathFor(checkpoint.RunId);
        string lockPath = path + ".lock";
        using FileStream fileLock = Acquire(lockPath);
        _store.Save(path, checkpoint);
    }

    public bool TryLoad(string runId, out RunCheckpoint? checkpoint)
    {
        string path = PathFor(runId);
        if (!File.Exists(path))
        {
            checkpoint = null;
            return false;
        }

        try
        {
            checkpoint = JsonSerializer.Deserialize<RunCheckpoint>(
                AtomicJsonStore.ReadUtf8(path), JsonDefaults.Options);
            return checkpoint is not null;
        }
        catch (Exception exception) when (exception is JsonException or IOException)
        {
            Quarantine(path);
            checkpoint = null;
            return false;
        }
    }

    public IReadOnlyList<RunCheckpoint> LoadAll()
    {
        List<RunCheckpoint> checkpoints = [];
        foreach (string path in System.IO.Directory.EnumerateFiles(_paths.RunsDirectory, "*.json"))
        {
            try
            {
                RunCheckpoint? checkpoint = JsonSerializer.Deserialize<RunCheckpoint>(
                    AtomicJsonStore.ReadUtf8(path), JsonDefaults.Options);
                if (checkpoint is not null && checkpoint.RunId.Length > 0)
                {
                    checkpoints.Add(checkpoint);
                }
            }
            catch (Exception exception) when (exception is JsonException or IOException)
            {
                Quarantine(path);
            }
        }
        return checkpoints;
    }

    public void Delete(string runId)
    {
        string path = PathFor(runId);
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
            string lockPath = path + ".lock";
            if (File.Exists(lockPath))
            {
                File.Delete(lockPath);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    public void Cleanup()
    {
        DateTime threshold = DateTime.UtcNow.AddDays(-30);
        if (!System.IO.Directory.Exists(_paths.RunsDirectory))
        {
            return;
        }
        foreach (string path in System.IO.Directory.EnumerateFiles(_paths.RunsDirectory, "*.json"))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(path) < threshold)
                {
                    File.Delete(path);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private static FileStream Acquire(string path)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (attempt >= 39)
                {
                    throw;
                }
                Thread.Sleep(25);
            }
        }
    }

    private static void Quarantine(string path)
    {
        try
        {
            File.Move(path, $"{path}.corrupt-{DateTime.UtcNow:yyyyMMddHHmmssfff}", false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string Sanitize(string value) =>
        string.Concat(value.Select(character =>
            char.IsLetterOrDigit(character) || character is '_' or '-' ? character : '_'));
}
