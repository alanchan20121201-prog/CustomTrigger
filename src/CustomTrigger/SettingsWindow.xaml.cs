using System.Diagnostics;
using System.Windows;
using CustomTrigger.Models;
using CustomTrigger.Services;

namespace CustomTrigger;

public partial class SettingsWindow : Window
{
    private readonly AppController _controller;
    private bool _initializing = true;

    public SettingsWindow(AppController controller)
    {
        _controller = controller;
        InitializeComponent();
        SettingsModel settings = controller.Settings;
        StartWithWindowsCheckBox.IsChecked = settings.StartWithWindows;
        MinimizeToTrayCheckBox.IsChecked = settings.MinimizeToTray;
        ResumeWaitingCheckBox.IsChecked = settings.ResumeWaitingOnStart;
        ConfirmLockCheckBox.IsChecked = settings.ConfirmLock;
        ConfirmMuteCheckBox.IsChecked = settings.ConfirmMute;
        LogTimestampCheckBox.IsChecked = settings.LogTimestamp;
        LogLevelCombo.SelectedIndex = settings.LogLevel == "verbose" ? 1 : 0;
        RetentionTextBox.Text = settings.LogRetentionDays.ToString();
        HistoryLimitTextBox.Text = settings.HistoryLimit.ToString();
        AllowScriptsCheckBox.IsChecked = settings.AllowScripts;
        DataPathText.Text = controller.Paths.DataDirectory;
        UpdateTimestampWarning();
        _initializing = false;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(RetentionTextBox.Text, out int retention) ||
            !int.TryParse(HistoryLimitTextBox.Text, out int historyLimit) ||
            retention is < 1 or > 3650 ||
            historyLimit is < 20 or > 5000)
        {
            MessageBox.Show(this, "保留天數需為 1–3650，歷史筆數需為 20–5000。", "設定值無效",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SettingsModel updated = _controller.Settings.Clone();
        updated.StartWithWindows = StartWithWindowsCheckBox.IsChecked == true;
        updated.MinimizeToTray = MinimizeToTrayCheckBox.IsChecked == true;
        updated.ResumeWaitingOnStart = ResumeWaitingCheckBox.IsChecked == true;
        updated.ConfirmLock = ConfirmLockCheckBox.IsChecked == true;
        updated.ConfirmMute = ConfirmMuteCheckBox.IsChecked == true;
        updated.LogTimestamp = LogTimestampCheckBox.IsChecked == true;
        updated.LogLevel = (LogLevelCombo.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag?.ToString() ??
                           "normal";
        updated.LogRetentionDays = retention;
        updated.HistoryLimit = historyLimit;
        updated.AllowScripts = AllowScriptsCheckBox.IsChecked == true;
        try
        {
            _controller.SaveSettings(updated);
            Close();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or InvalidOperationException)
        {
            MessageBox.Show(this, "無法儲存設定：" + exception.Message, "設定",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private void LogTimestamp_Changed(object sender, RoutedEventArgs e) => UpdateTimestampWarning();

    private void AllowScripts_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializing)
        {
            return;
        }
        if (AllowScriptsCheckBox.IsChecked != true)
        {
            return;
        }
        MessageBoxResult answer = MessageBox.Show(this,
            "腳本可以用你的權限讀寫任何檔案、連網、執行任何程式；CustomTrigger 無法限制內容。" +
            Environment.NewLine + Environment.NewLine + "確定要開啟腳本積木嗎？",
            "開啟腳本積木", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
        if (answer == MessageBoxResult.OK)
        {
            return;
        }
        _initializing = true;
        AllowScriptsCheckBox.IsChecked = false;
        _initializing = false;
    }

    private void UpdateTimestampWarning()
    {
        if (TimestampWarning is not null)
        {
            TimestampWarning.Visibility = LogTimestampCheckBox.IsChecked == false
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }

    private void OpenDataFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                "explorer.exe");
            ProcessStartInfo startInfo = new()
            {
                FileName = explorer,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add(_controller.Paths.DataDirectory);
            Process.Start(startInfo)?.Dispose();
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or IOException)
        {
            MessageBox.Show(this, "無法開啟資料夾。", "設定",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
