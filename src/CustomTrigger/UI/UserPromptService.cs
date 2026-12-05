using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CustomTrigger.Actions;

namespace CustomTrigger.UI;

public sealed class UserPromptService : IUserPromptService
{
    private readonly SemaphoreSlim _modalGate = new(1, 1);

    public async Task<DialogPromptResult> ShowDialogAsync(string title, string body,
        bool cancelButton, TimeSpan timeout, CancellationToken cancellationToken)
    {
        await _modalGate.WaitAsync(cancellationToken);
        try
        {
            return await ShowDialogCoreAsync(title, body, cancelButton, timeout, cancellationToken);
        }
        finally
        {
            _modalGate.Release();
        }
    }

    public async Task<PromptChoice?> ChooseAsync(string title, IReadOnlyList<string> choices,
        TimeSpan timeout, CancellationToken cancellationToken)
    {
        await _modalGate.WaitAsync(cancellationToken);
        try
        {
            return await ChooseCoreAsync(title, choices, timeout, cancellationToken);
        }
        finally
        {
            _modalGate.Release();
        }
    }

    private static Task<DialogPromptResult> ShowDialogCoreAsync(string title, string body,
        bool cancelButton, TimeSpan timeout, CancellationToken cancellationToken)
    {
        TaskCompletionSource<DialogPromptResult> completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        Application.Current.Dispatcher.InvokeAsync(() =>
        {
            Window window = CreateBaseWindow(title);
            StackPanel panel = new() { Margin = new Thickness(24) };
            panel.Children.Add(new TextBlock
            {
                Text = body,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 17,
                Margin = new Thickness(0, 0, 0, 18)
            });
            TextBlock countdown = new()
            {
                Foreground = System.Windows.Media.Brushes.DimGray,
                Margin = new Thickness(0, 0, 0, 12)
            };
            panel.Children.Add(countdown);
            StackPanel buttons = new()
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            Button cancel = new() { Content = "取消", MinWidth = 90 };
            Button confirm = new() { Content = "確定", MinWidth = 90 };
            confirm.Style = (Style)Application.Current.FindResource("PrimaryButton");
            if (cancelButton)
            {
                buttons.Children.Add(cancel);
            }
            buttons.Children.Add(confirm);
            panel.Children.Add(buttons);
            window.Content = panel;

            bool answered = false;
            void Answer(DialogPromptResult result)
            {
                if (answered)
                {
                    return;
                }
                answered = true;
                window.Close();
                completion.TrySetResult(result);
            }

            confirm.Click += (_, _) => Answer(new DialogPromptResult(true, false, false));
            cancel.Click += (_, _) => Answer(new DialogPromptResult(false, false, true));
            window.Closed += (_, _) => Answer(new DialogPromptResult(false, false, true));
            Countdown(countdown, window, timeout, () =>
                Answer(new DialogPromptResult(false, true, true)));
            cancellationToken.Register(() =>
                window.Dispatcher.InvokeAsync(() => Answer(new DialogPromptResult(false, false, true))));
            window.ShowDialog();
        });
        return completion.Task;
    }

    private static Task<PromptChoice?> ChooseCoreAsync(string title, IReadOnlyList<string> choices,
        TimeSpan timeout, CancellationToken cancellationToken)
    {
        TaskCompletionSource<PromptChoice?> completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        Application.Current.Dispatcher.InvokeAsync(() =>
        {
            Window window = CreateBaseWindow(title);
            window.Width = 480;
            StackPanel panel = new() { Margin = new Thickness(24) };
            panel.Children.Add(new TextBlock
            {
                Text = "請選擇一個選項",
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 12)
            });
            TextBlock countdown = new()
            {
                Foreground = System.Windows.Media.Brushes.DimGray,
                Margin = new Thickness(0, 8, 0, 0)
            };
            bool answered = false;
            void Answer(int index)
            {
                if (answered)
                {
                    return;
                }
                answered = true;
                window.Close();
                completion.TrySetResult(index < 0
                    ? null
                    : new PromptChoice(choices[index], index));
            }
            for (int index = 0; index < choices.Count; index++)
            {
                Button choice = new()
                {
                    Content = choices[index],
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(0, 4, 0, 4)
                };
                int selected = index;
                choice.Click += (_, _) => Answer(selected);
                panel.Children.Add(choice);
            }
            Button cancel = new() { Content = "取消", HorizontalAlignment = HorizontalAlignment.Right };
            cancel.Click += (_, _) => Answer(-1);
            panel.Children.Add(cancel);
            panel.Children.Add(countdown);
            window.Content = panel;
            window.Closed += (_, _) => Answer(-1);
            Countdown(countdown, window, timeout, () => Answer(-1));
            cancellationToken.Register(() =>
                window.Dispatcher.InvokeAsync(() => Answer(-1)));
            window.ShowDialog();
        });
        return completion.Task;
    }

    private static Window CreateBaseWindow(string title) => new()
    {
        Title = title,
        Width = 470,
        Height = 240,
        WindowStartupLocation = WindowStartupLocation.CenterScreen,
        ResizeMode = ResizeMode.NoResize,
        Topmost = true,
        ShowInTaskbar = true
    };

    private static void Countdown(TextBlock text, Window window, TimeSpan timeout, Action expired)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
        timer.Tick += (_, _) =>
        {
            TimeSpan remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                timer.Stop();
                expired();
                return;
            }
            text.Text = $"{(int)Math.Ceiling(remaining.TotalSeconds)} 秒內未回應將取消";
        };
        text.Text = $"{(int)Math.Ceiling(timeout.TotalSeconds)} 秒內未回應將取消";
        timer.Start();
        window.Closed += (_, _) => timer.Stop();
    }
}
