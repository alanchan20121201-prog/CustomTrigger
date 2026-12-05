using Microsoft.Win32;

namespace CustomTrigger.Services;

public static class StartupManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "CustomTrigger";

    public static bool IsEnabled()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
        return key?.GetValue(ValueName) is string value && !string.IsNullOrWhiteSpace(value);
    }

    public static void Apply(bool enabled)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true)
                                ?? throw new InvalidOperationException("無法開啟使用者啟動項目。");
        if (enabled)
        {
            string executable = Environment.ProcessPath ??
                                throw new InvalidOperationException("找不到目前程式路徑。");
            string command = "\"" + executable + "\"";
            key.SetValue(ValueName, command, RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}
