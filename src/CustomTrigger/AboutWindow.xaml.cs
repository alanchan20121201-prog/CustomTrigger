using System.Reflection;
using System.Windows;

namespace CustomTrigger;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        Version? version = Assembly.GetExecutingAssembly().GetName().Version;
        string display = version is null ? "1.1.0" : $"{version.Major}.{version.Minor}.{version.Build}";
        VersionText.Text = $"版本 {display}";
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
