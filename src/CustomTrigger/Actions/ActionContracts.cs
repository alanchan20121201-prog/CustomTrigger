using CustomTrigger.Models;
using System.Diagnostics;

namespace CustomTrigger.Actions;

public sealed record ActionExecutionResult(
    string Result,
    string? ErrorCode = null,
    string? Error = null,
    string? Output = null,
    string? Summary = null)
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

public interface IClipboardController
{
    string GetText();
    void SetText(string text);
}

public interface ISoundPlayer
{
    void Play(string sound, string? filePath);
}

public interface IPowerController
{
    void Execute(string mode, int delaySeconds);
}

public interface IProcessLauncher
{
    void Start(ProcessStartInfo startInfo);
}

public sealed record PromptChoice(string Text, int Index);
public sealed record DialogPromptResult(bool Confirmed, bool TimedOut, bool Cancelled);

public interface IUserPromptService
{
    Task<DialogPromptResult> ShowDialogAsync(string title, string body, bool cancelButton, TimeSpan timeout,
        CancellationToken cancellationToken);

    Task<PromptChoice?> ChooseAsync(string title, IReadOnlyList<string> choices, TimeSpan timeout,
        CancellationToken cancellationToken);
}

public sealed class AllowUserPromptService : IUserPromptService
{
    public Task<DialogPromptResult> ShowDialogAsync(string title, string body, bool cancelButton,
        TimeSpan timeout, CancellationToken cancellationToken) =>
        Task.FromResult(new DialogPromptResult(true, false, false));

    public Task<PromptChoice?> ChooseAsync(string title, IReadOnlyList<string> choices, TimeSpan timeout,
        CancellationToken cancellationToken) =>
        Task.FromResult<PromptChoice?>(new PromptChoice(choices.FirstOrDefault() ?? "", 0));
}
