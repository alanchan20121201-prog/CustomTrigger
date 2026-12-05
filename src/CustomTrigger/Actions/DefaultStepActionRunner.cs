using System.ComponentModel;
using System.Diagnostics;
using System.Media;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text;
using CustomTrigger.Models;
using CustomTrigger.Services;

namespace CustomTrigger.Actions;

public sealed class DefaultStepActionRunner : IStepActionRunner
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private readonly ITrayNotifier _trayNotifier;
    private readonly ISystemMuteController _muteController;
    private readonly IClipboardController _clipboard;
    private readonly ISoundPlayer _soundPlayer;
    private readonly IPowerController _powerController;
    private readonly IProcessLauncher _processLauncher;
    private readonly Func<TimeSpan, CancellationToken, Task> _muteDelay;
    private int _muteGeneration;

    public DefaultStepActionRunner(ITrayNotifier trayNotifier, ISystemMuteController muteController,
        IClipboardController? clipboard = null, ISoundPlayer? soundPlayer = null,
        IPowerController? powerController = null, IProcessLauncher? processLauncher = null,
        Func<TimeSpan, CancellationToken, Task>? muteDelay = null)
    {
        _trayNotifier = trayNotifier;
        _muteController = muteController;
        _clipboard = clipboard ?? new WindowsClipboardController();
        _soundPlayer = soundPlayer ?? new SystemSoundPlayer();
        _powerController = powerController ?? new WindowsPowerController();
        _processLauncher = processLauncher ?? new WindowsProcessLauncher();
        _muteDelay = muteDelay ?? ((delay, token) => Task.Delay(delay, token));
    }

    public Task<ActionExecutionResult> ExecuteAsync(StepDefinition step,
        CancellationToken cancellationToken)
    {
        return Task.Run(() => ExecuteCore(step, cancellationToken), cancellationToken);
    }

    private ActionExecutionResult ExecuteCore(StepDefinition step, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return step.Type switch
        {
            RuleTypes.OpenFolder => OpenFolder(step, cancellationToken),
            RuleTypes.OpenFile => OpenFile(step, cancellationToken),
            RuleTypes.RunProgram => RunProgram(step, cancellationToken),
            RuleTypes.Notify => Notify(step),
            RuleTypes.LockScreen => LockScreen(),
            RuleTypes.Mute => Mute(step),
            RuleTypes.Power => Power(step),
            RuleTypes.FileOp => FileOperation(step, cancellationToken),
            RuleTypes.WriteFile => WriteFile(step, cancellationToken),
            RuleTypes.Clipboard => ClipboardAction(step),
            RuleTypes.PlaySound => PlaySound(step, cancellationToken),
            _ => ActionExecutionResult.Failed("unsupported_action", $"不支援的動作：{step.Type}")
        };
    }

    private ActionExecutionResult OpenFolder(StepDefinition step,
        CancellationToken cancellationToken)
    {
        string folderPath = PrivacyMasker.GetString(step.Params, "path");
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
        {
            return ActionExecutionResult.Failed("path_not_found", "資料夾不存在或目前無法連線。");
        }
        cancellationToken.ThrowIfCancellationRequested();
        ProcessStartInfo startInfo = new()
        {
            FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                "explorer.exe"),
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add(folderPath);
        return StartAndReport(startInfo, "Windows 未建立檔案總管程序。",
            $"已開啟資料夾：{PrivacyMasker.MaskPath(folderPath)}");
    }

    private ActionExecutionResult OpenFile(StepDefinition step,
        CancellationToken cancellationToken)
    {
        string filePath = PrivacyMasker.GetString(step.Params, "path");
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return ActionExecutionResult.Failed("path_not_found", "檔案不存在或目前無法存取。");
        }
        if (new[] { ".exe", ".bat", ".cmd", ".ps1" }
            .Contains(Path.GetExtension(filePath), StringComparer.OrdinalIgnoreCase))
        {
            return ActionExecutionResult.Failed("unsafe_file_type",
                "不可用「打開檔案」啟動 .exe/.bat/.cmd/.ps1；請改用「執行程式」。");
        }
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            ProcessStartInfo startInfo = new(filePath)
            {
                UseShellExecute = true
            };
            _processLauncher.Start(startInfo);
            return new ActionExecutionResult(StepResults.Ok,
                Summary: $"已用預設程式打開：{PrivacyMasker.MaskPath(filePath)}");
        }
        catch (Exception exception) when (exception is Win32Exception or UnauthorizedAccessException
                                              or IOException)
        {
            return MapStartException(exception);
        }
    }

    private ActionExecutionResult RunProgram(StepDefinition step,
        CancellationToken cancellationToken)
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
            ProcessStartInfo startInfo = ProgramStartInfoFactory.Create(programPath, arguments,
                workingDirectory);
            _processLauncher.Start(startInfo);
            return new ActionExecutionResult(StepResults.Ok,
                Summary: $"已啟動程式：{PrivacyMasker.MaskPath(programPath)}");
        }
        catch (ArgumentException)
        {
            return ActionExecutionResult.Failed("invalid_arguments",
                "參數格式無效；請使用每行一個參數或 JSON 字串陣列。");
        }
        catch (Exception exception) when (exception is Win32Exception or UnauthorizedAccessException
                                              or IOException)
        {
            return MapStartException(exception);
        }
    }

    private ActionExecutionResult Notify(StepDefinition step)
    {
        string title = PrivacyMasker.GetString(step.Params, "title");
        string body = PrivacyMasker.GetString(step.Params, "body");
        try
        {
            _trayNotifier.ShowNotification(title, body);
            return new ActionExecutionResult(StepResults.Ok,
                Summary: "系統匣通知已送出（內容不進日誌）");
        }
        catch (Exception exception) when (exception is InvalidOperationException or ObjectDisposedException)
        {
            return ActionExecutionResult.Failed("notify_failed", "系統匣通知無法顯示。");
        }
    }

    private static ActionExecutionResult LockScreen()
    {
        try
        {
            return NativeMethods.LockWorkStation()
                ? new ActionExecutionResult(StepResults.Ok, Summary: "已鎖定工作階段")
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
            Interlocked.Increment(ref _muteGeneration);
            if (mode == "unmute")
            {
                _muteController.SetMuted(false);
                return new ActionExecutionResult(StepResults.Ok, Summary: "已取消靜音");
            }
            _muteController.SetMuted(true);
            if (mode == "untilManual")
            {
                return new ActionExecutionResult(StepResults.Ok, Summary: "靜音直到手動取消");
            }

            int generation = Volatile.Read(ref _muteGeneration);
            _ = RestoreMuteLaterAsync(TimeSpan.FromMinutes(minutes), generation, wasMuted);
            return new ActionExecutionResult(StepResults.Ok,
                Summary: $"靜音 {minutes} 分鐘");
        }
        catch (Exception exception) when (exception is COMException or InvalidOperationException
                                              or IOException)
        {
            return ActionExecutionResult.Failed("mute_failed", "無法控制目前預設音訊輸出。");
        }
    }

    private ActionExecutionResult Power(StepDefinition step)
    {
        string mode = PrivacyMasker.GetString(step.Params, "mode");
        int delaySeconds = Math.Clamp(PrivacyMasker.GetInt(step.Params, "delaySeconds", 30), 0, 300);
        try
        {
            _powerController.Execute(mode, delaySeconds);
            return new ActionExecutionResult(StepResults.Ok,
                Summary: $"已要求電源動作 {mode}，延遲 {delaySeconds} 秒");
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException
                                              or UnauthorizedAccessException or IOException)
        {
            return ActionExecutionResult.Failed("power_failed", "Windows 未接受電源動作。");
        }
    }

    private static ActionExecutionResult FileOperation(StepDefinition step,
        CancellationToken cancellationToken)
    {
        string source = Path.GetFullPath(PrivacyMasker.GetString(step.Params, "source"));
        string destination = Path.GetFullPath(PrivacyMasker.GetString(step.Params, "destination"));
        string mode = PrivacyMasker.GetString(step.Params, "mode");
        string conflict = PrivacyMasker.GetString(step.Params, "conflict");
        bool sourceIsDirectory = Directory.Exists(source);
        if (!sourceIsDirectory && !File.Exists(source))
        {
            return ActionExecutionResult.Failed("path_not_found", "來源檔案或資料夾不存在。");
        }

        string resolvedDestination = ResolveDestination(source, destination, sourceIsDirectory);
        if ((File.Exists(resolvedDestination) || Directory.Exists(resolvedDestination)) &&
            conflict == "skip")
        {
            return ActionExecutionResult.Skipped("same_name",
                $"同名項目已存在，依設定略過：{PrivacyMasker.MaskPath(resolvedDestination)}");
        }
        if ((File.Exists(resolvedDestination) || Directory.Exists(resolvedDestination)) &&
            conflict == "rename")
        {
            resolvedDestination = UniqueDestination(resolvedDestination);
        }

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            string? parent = Path.GetDirectoryName(resolvedDestination);
            if (!string.IsNullOrWhiteSpace(parent))
            {
                Directory.CreateDirectory(parent);
            }
            if (Directory.Exists(resolvedDestination) && conflict == "overwrite")
            {
                Directory.Delete(resolvedDestination, recursive: true);
            }
            else if (File.Exists(resolvedDestination) && conflict == "overwrite")
            {
                File.Delete(resolvedDestination);
            }

            if (mode == "move")
            {
                MovePath(source, resolvedDestination, sourceIsDirectory);
            }
            else if (sourceIsDirectory)
            {
                CopyDirectory(source, resolvedDestination);
            }
            else
            {
                File.Copy(source, resolvedDestination, overwrite: conflict == "overwrite");
            }
            return new ActionExecutionResult(StepResults.Ok,
                Output: resolvedDestination,
                Summary: $"目的：{PrivacyMasker.MaskPath(resolvedDestination)}");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ActionExecutionResult.Failed("file_op_failed",
                "檔案操作失敗；跨磁碟移動可能已留下部分檔案。");
        }
    }

    private static ActionExecutionResult WriteFile(StepDefinition step,
        CancellationToken cancellationToken)
    {
        string path = Path.GetFullPath(PrivacyMasker.GetString(step.Params, "path"));
        string content = PrivacyMasker.GetString(step.Params, "content");
        string mode = PrivacyMasker.GetString(step.Params, "mode");
        bool createDirectory = step.Params["createDirectory"]?.GetValue<bool>() ?? true;
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            if (createDirectory)
            {
                string? parent = Path.GetDirectoryName(path);
                if (!string.IsNullOrWhiteSpace(parent))
                {
                    Directory.CreateDirectory(parent);
                }
            }
            if (mode == "append")
            {
                using FileStream stream = new(path, FileMode.Append, FileAccess.Write, FileShare.Read);
                using StreamWriter writer = new(stream, Utf8NoBom);
                writer.Write(content);
            }
            else
            {
                Infrastructure.AtomicJsonStore.WriteUtf8NoBom(path, content);
            }
            return new ActionExecutionResult(StepResults.Ok,
                Summary: $"已{(mode == "append" ? "附加" : "覆寫")}文字檔：{PrivacyMasker.MaskPath(path)}");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ActionExecutionResult.Failed("write_failed", "無法寫入文字檔。");
        }
    }

    private ActionExecutionResult ClipboardAction(StepDefinition step)
    {
        string mode = PrivacyMasker.GetString(step.Params, "mode");
        try
        {
            if (mode == "read")
            {
                string text = _clipboard.GetText();
                return new ActionExecutionResult(StepResults.Ok, Output: text,
                    Summary: "已從剪貼板讀取文字（內容不進日誌）");
            }
            _clipboard.SetText(PrivacyMasker.GetString(step.Params, "content"));
            return new ActionExecutionResult(StepResults.Ok,
                Summary: "已寫入剪貼板（內容不進日誌）");
        }
        catch (Exception exception) when (exception is ExternalException or InvalidOperationException
                                              or IOException)
        {
            return ActionExecutionResult.Failed("clipboard_failed", "無法存取 Windows 剪貼板。");
        }
    }

    private ActionExecutionResult PlaySound(StepDefinition step,
        CancellationToken cancellationToken)
    {
        string sound = PrivacyMasker.GetString(step.Params, "sound");
        string path = PrivacyMasker.GetString(step.Params, "path");
        if (sound == "file" && (!File.Exists(path) ||
                                !path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)))
        {
            return ActionExecutionResult.Failed("path_not_found", "找不到指定的 .wav 音效檔。");
        }
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            _soundPlayer.Play(sound, path);
            return new ActionExecutionResult(StepResults.Ok, Summary: "已播放音效");
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException
                                              or ObjectDisposedException)
        {
            return ActionExecutionResult.Failed("sound_failed", "無法播放指定音效。");
        }
    }

    private async Task RestoreMuteLaterAsync(TimeSpan delay, int generation, bool wasMuted)
    {
        await _muteDelay(delay, CancellationToken.None).ConfigureAwait(false);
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
            // The output device can disappear while the restore timer is pending.
        }
    }

    private ActionExecutionResult StartAndReport(ProcessStartInfo startInfo,
        string failureMessage, string summary)
    {
        try
        {
            _processLauncher.Start(startInfo);
            return new ActionExecutionResult(StepResults.Ok, Summary: summary);
        }
        catch (Exception exception) when (exception is Win32Exception or UnauthorizedAccessException
                                              or IOException)
        {
            return MapStartException(exception);
        }
    }

    private static string ResolveDestination(string source, string destination, bool sourceIsDirectory)
    {
        string trimmed = destination.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        bool destinationIsExistingDirectory = Directory.Exists(trimmed);
        bool destinationLooksLikeDirectory = destination.EndsWith(Path.DirectorySeparatorChar) ||
                                             destination.EndsWith(Path.AltDirectorySeparatorChar);
        if (destinationIsExistingDirectory || destinationLooksLikeDirectory)
        {
            return Path.Combine(trimmed, Path.GetFileName(
                source.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
        }
        return trimmed;
    }

    private static string UniqueDestination(string path)
    {
        string directory = Path.GetDirectoryName(path) ?? "";
        string name = sourceName(path);
        string extension = Path.GetExtension(path);
        for (int index = 1; ; index++)
        {
            string candidate = Path.Combine(directory, $"{name} ({index}){extension}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        static string sourceName(string value)
        {
            string fileName = Path.GetFileNameWithoutExtension(value);
            return string.IsNullOrWhiteSpace(fileName) ? "項目" : fileName;
        }
    }

    private static void MovePath(string source, string destination, bool sourceIsDirectory)
    {
        if (sourceIsDirectory)
        {
            try
            {
                Directory.Move(source, destination);
                return;
            }
            catch (IOException)
            {
                CopyDirectory(source, destination);
                Directory.Delete(source, recursive: true);
                return;
            }
        }
        try
        {
            File.Move(source, destination, overwrite: true);
        }
        catch (IOException)
        {
            File.Copy(source, destination, overwrite: true);
            File.Delete(source);
        }
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(source, file);
            string target = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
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

public sealed class WindowsClipboardController : IClipboardController
{
    public string GetText() => RunOnSta(System.Windows.Clipboard.GetText);

    public void SetText(string text) => RunOnSta(() => System.Windows.Clipboard.SetText(text ?? ""));

    private static T RunOnSta<T>(Func<T> operation)
    {
        T result = default!;
        ExceptionDispatchInfo? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                result = operation();
            }
            catch (Exception exception)
            {
                failure = ExceptionDispatchInfo.Capture(exception);
            }
        })
        {
            IsBackground = true
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
        return result;
    }

    private static void RunOnSta(Action operation) =>
        RunOnSta(() =>
        {
            operation();
            return true;
        });
}

public sealed class WindowsProcessLauncher : IProcessLauncher
{
    public void Start(ProcessStartInfo startInfo)
    {
        using Process? process = Process.Start(startInfo);
        if (process is null)
        {
            throw new InvalidOperationException("Windows 未建立程序。");
        }
    }
}

public sealed class SystemSoundPlayer : ISoundPlayer
{
    public void Play(string sound, string? filePath)
    {
        switch (sound)
        {
            case "information":
                SystemSounds.Asterisk.Play();
                break;
            case "warning":
                SystemSounds.Exclamation.Play();
                break;
            case "error":
                SystemSounds.Hand.Play();
                break;
            case "file":
                using (SoundPlayer player = new(filePath ?? ""))
                {
                    player.Play();
                }
                break;
            default:
                SystemSounds.Beep.Play();
                break;
        }
    }
}

public sealed class WindowsPowerController : IPowerController
{
    public void Execute(string mode, int delaySeconds)
    {
        string arguments = mode switch
        {
            "logoff" => "/l",
            "restart" => $"/r /t {delaySeconds}",
            "shutdown" => $"/s /t {delaySeconds}",
            _ => throw new InvalidOperationException("不支援的電源模式。")
        };
        ProcessStartInfo startInfo = new()
        {
            FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
                "shutdown.exe"),
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using Process? process = Process.Start(startInfo);
        if (process is null)
        {
            throw new InvalidOperationException("Windows 未啟動電源命令。");
        }
    }
}
