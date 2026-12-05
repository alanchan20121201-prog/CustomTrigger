using CustomTrigger.Models;

namespace CustomTrigger.Actions;

public sealed record ActionExecutionResult(
    string Result,
    string? ErrorCode = null,
    string? Error = null)
{
    public static ActionExecutionResult Ok() => new(StepResults.Ok);

    public static ActionExecutionResult Failed(string code, string message) =>
        new(StepResults.Failed, code, message);

    public static ActionExecutionResult Skipped(string code, string message) =>
        new(StepResults.Skipped, code, message);
}

public interface IStepActionRunner
{
    Task<ActionExecutionResult> ExecuteAsync(StepDefinition step, CancellationToken cancellationToken);
}

public interface IConfirmationService
{
    Task<bool> ConfirmAsync(string ruleName, string message, TimeSpan timeout, CancellationToken cancellationToken);
}

public sealed class AllowConfirmationService : IConfirmationService
{
    public Task<bool> ConfirmAsync(string ruleName, string message, TimeSpan timeout,
        CancellationToken cancellationToken) => Task.FromResult(true);
}

public interface ITrayNotifier
{
    void ShowNotification(string title, string body);
}

public sealed class RecordingTrayNotifier : ITrayNotifier
{
    private readonly List<(string Title, string Body)> _messages = [];
    public IReadOnlyList<(string Title, string Body)> Messages => _messages;
    public void ShowNotification(string title, string body) => _messages.Add((title, body));
}

public interface ISystemMuteController
{
    void SetMuted(bool muted);
    bool IsMuted();
}
