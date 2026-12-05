using CustomTrigger.Models;

namespace CustomTrigger.Execution;

public sealed class CheckpointRecoveryService
{
    private readonly RunCheckpointStore _store;

    public CheckpointRecoveryService(RunCheckpointStore store)
    {
        _store = store;
    }

    public IReadOnlyList<Task<RunRecord>> StartRecovery(IReadOnlyList<Rule> rules,
        RuleExecutionService execution, bool resumeWaitingOnStart)
    {
        Dictionary<string, Rule> byId = rules.ToDictionary(rule => rule.Id,
            StringComparer.OrdinalIgnoreCase);
        List<Task<RunRecord>> pending = [];
        foreach (RunCheckpoint checkpoint in _store.LoadAll())
        {
            if (!byId.TryGetValue(checkpoint.RuleId, out Rule? rule))
            {
                execution.RecordInterrupted(checkpoint, "rule_changed");
                continue;
            }
            if (!string.Equals(checkpoint.RuleHash, RuleHash.Compute(rule),
                    StringComparison.Ordinal))
            {
                execution.RecordInterrupted(checkpoint, "rule_changed");
                continue;
            }
            if (checkpoint.State != "waiting" || !resumeWaitingOnStart)
            {
                execution.RecordInterrupted(checkpoint,
                    checkpoint.State == "waiting" ? "resume_disabled" : checkpoint.State);
                continue;
            }
            pending.Add(execution.ResumeFromCheckpointAsync(rule.Clone(), checkpoint));
        }
        return pending;
    }
}
