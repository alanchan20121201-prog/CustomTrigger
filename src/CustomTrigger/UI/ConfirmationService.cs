using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CustomTrigger.Actions;

namespace CustomTrigger.UI;

public sealed class ConfirmationService : IConfirmationService
{
    public Task<bool> ConfirmAsync(string ruleName, string message, TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        TaskCompletionSource<bool> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Application.Current.Dispatcher.InvokeAsync(() =>
        {
            Window window = new()
            {
                Title = "需要確認",
                Width = 430,
                Height = 220,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ResizeMode = ResizeMode.NoResize,
                Topmost = true,
                ShowInTaskbar = true
            };
            StackPanel panel = new() { Margin = new Thickness(24) };
            TextBlock ruleText = new()
            {
                Text = ruleName,
                FontSize = 13,
                Foreground = System.Windows.Media.Brushes.DimGray
            };
            TextBlock messageText = new()
            {
                Text = message,
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 10, 0, 12)
            };
            TextBlock countdown = new()
            {
                Text = $"{(int)timeout.TotalSeconds} 秒內未回應將取消",
                Foreground = System.Windows.Media.Brushes.DimGray
            };
            StackPanel buttons = new()
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 16, 0, 0)
            };
            Button cancelButton = new() { Content = "取消", MinWidth = 90 };
            Button confirmButton = new() { Content = "繼續", MinWidth = 90 };
            confirmButton.Style = (Style)Application.Current.FindResource("PrimaryButton");
            buttons.Children.Add(cancelButton);
            buttons.Children.Add(confirmButton);
            panel.Children.Add(ruleText);
            panel.Children.Add(messageText);
            panel.Children.Add(countdown);
            panel.Children.Add(buttons);
            window.Content = panel;

            bool answered = false;
            void Answer(bool result)
            {
                if (answered)
                {
                    return;
                }
                answered = true;
                window.Close();
                completion.TrySetResult(result);
            }

            confirmButton.Click += (_, _) => Answer(true);
            cancelButton.Click += (_, _) => Answer(false);
            window.Closed += (_, _) => Answer(false);
            DateTime deadline = DateTime.UtcNow + timeout;
            DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
            timer.Tick += (_, _) =>
            {
                TimeSpan remaining = deadline - DateTime.UtcNow;
                if (remaining <= TimeSpan.Zero)
                {
                    timer.Stop();
                    Answer(false);
                    return;
                }
                countdown.Text = $"{(int)Math.Ceiling(remaining.TotalSeconds)} 秒內未回應將取消";
            };
            timer.Start();
            cancellationToken.Register(() =>
            {
                window.Dispatcher.InvokeAsync(() => Answer(false));
            });
            window.ShowDialog();
            timer.Stop();
        });
        return completion.Task;
    }
}
