using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using CustomTrigger.Models;
using CustomTrigger.Services;

namespace CustomTrigger.Actions;

public sealed class DefaultStepActionRunner : IStepActionRunner
{
    private readonly ITrayNotifier _trayNotifier;
    private readonly ISystemMuteController _muteController;
    private int _muteGeneration;

    public DefaultStepActionRunner(ITrayNotifier trayNotifier, ISystemMuteController muteController)
    {
        _trayNotifier = trayNotifier;
        _muteController = muteController;
    }

    public Task<ActionExecutionResult> ExecuteAsync(StepDefinition step, CancellationToken cancellationToken)
    {
        return Task.Run(() => ExecuteCore(step, cancellationToken), cancellationToken);
    }

    private ActionExecutionResult ExecuteCore(StepDefinition step, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return step.Type switch
        {
            RuleTypes.OpenFolder => OpenFolder(step, cancellationToken),
            RuleTypes.RunProgram => RunProgram(step, cancellationToken),
            RuleTypes.LockScreen => LockScreen(),
            RuleTypes.Mute => Mute(step),
            RuleTypes.Notify => Notify(step),
            _ => ActionExecutionResult.Failed("unsupported_action", $"不支援的動作：{step.Type}")
        };
    }

    private static ActionExecutionResult OpenFolder(StepDefinition step, CancellationToken cancellationToken)
    {
        string folderPath = PrivacyMasker.GetString(step.Params, "path");
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return ActionExecutionResult.Failed("path_not_found", "未設定資料夾路徑。");
        }

        if (!Directory.Exists(folderPath))
        {
            return ActionExecutionResult.Failed("path_not_found", "資料夾不存在或目前無法連線。");
        }

        cancellationToken.ThrowIfCancellationRequested();
        string explorerPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "explorer.exe");
        ProcessStartInfo startInfo = new()
        {
            FileName = explorerPath,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add(folderPath);
        try
        {
            using Process? process = Process.Start(startInfo);
            return process is null
                ? ActionExecutionResult.Failed("start_failed", "Windows 未建立檔案總管程序。")
                : ActionExecutionResult.Ok();
        }
        catch (Exception exception) when (exception is Win32Exception or UnauthorizedAccessException or IOException)
        {
            return MapStartException(exception);
        }
    }

    private static ActionExecutionResult RunProgram(StepDefinition step, CancellationToken cancellationToken)
    {
        string programPath = PrivacyMasker.GetString(step.Params, "path");
        string arguments = PrivacyMasker.GetString(step.Params, "args");
        string workingDirectory = PrivacyMasker.GetString(step.Params, "workingDir");
        if (!File.Exists(programPath))
        {
            return ActionExecutionResult.Failed("path_not_found", "程式不存在或無法存取。");
        }
        if (!string.IsNullOrWhiteSpace(workingDirectory) && !Directory.Exists(workingDirectory))
        {
            return ActionExecutionResult.Failed("path_not_found", "工作目錄不存在。");
        }

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            ProcessStartInfo startInfo = ProgramStartInfoFactory.Create(programPath, arguments, workingDirectory);
            using Process? process = Process.Start(startInfo);
            return process is null
                ? ActionExecutionResult.Failed("start_failed", "Windows 未建立目標程序。")
                : ActionExecutionResult.Ok();
        }
        catch (ArgumentException)
        {
            return ActionExecutionResult.Failed("invalid_arguments", "參數格式無效；請使用每行一個參數或 JSON 字串陣列。");
        }
        catch (Exception exception) when (exception is Win32Exception or UnauthorizedAccessException or IOException)
        {
            return MapStartException(exception);
        }
    }

    private static ActionExecutionResult LockScreen()
    {
        try
        {
            return NativeMethods.LockWorkStation()
                ? ActionExecutionResult.Ok()
                : ActionExecutionResult.Failed("lock_failed", "Windows 未接受鎖定工作階段的請求。");
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            return ActionExecutionResult.Failed("lock_failed", "無法鎖定工作階段。");
        }
    }

    private ActionExecutionResult Mute(StepDefinition step)
    {
        string mode = PrivacyMasker.GetString(step.Params, "mode");
        int minutes = PrivacyMasker.GetInt(step.Params, "muteFor", 30);
        try
        {
            bool wasMuted = _muteController.IsMuted();
            int generation = Interlocked.Increment(ref _muteGeneration);
            _muteController.SetMuted(true);
            if (mode == "untilManual")
            {
                return ActionExecutionResult.Ok();
            }

            _ = RestoreMuteLaterAsync(TimeSpan.FromMinutes(minutes), generation, wasMuted);
            return ActionExecutionResult.Ok();
        }
        catch (Exception exception) when (exception is COMException or InvalidOperationException or IOException)
        {
            return ActionExecutionResult.Failed("mute_failed", "無法控制目前預設音訊輸出。");
        }
    }

    private ActionExecutionResult Notify(StepDefinition step)
    {
        string title = PrivacyMasker.GetString(step.Params, "title");
        string body = PrivacyMasker.GetString(step.Params, "body");
        try
        {
            _trayNotifier.ShowNotification(title, body);
            return ActionExecutionResult.Ok();
        }
        catch (Exception exception) when (exception is InvalidOperationException or ObjectDisposedException)
        {
            return ActionExecutionResult.Failed("notify_failed", "系統匣通知無法顯示。");
        }
    }

    private async Task RestoreMuteLaterAsync(TimeSpan delay, int generation, bool wasMuted)
    {
        await Task.Delay(delay).ConfigureAwait(false);
        if (Volatile.Read(ref _muteGeneration) != generation)
        {
            return;
        }
        try
        {
            _muteController.SetMuted(wasMuted);
        }
        catch (Exception exception) when (exception is COMException or InvalidOperationException)
        {
            // The device can disappear while the timer is pending.
        }
    }

    private static ActionExecutionResult MapStartException(Exception exception)
    {
        if (exception is Win32Exception win32 && win32.NativeErrorCode == 740)
        {
            return ActionExecutionResult.Failed("uac_denied", "Windows 拒絕或取消了提權請求。");
        }
        if (exception is UnauthorizedAccessException)
        {
            return ActionExecutionResult.Failed("permission_denied", "沒有權限啟動目標。");
        }
        return ActionExecutionResult.Failed("start_failed", "Windows 無法啟動目標。");
    }
}
