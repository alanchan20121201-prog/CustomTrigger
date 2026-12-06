using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using CustomTrigger.Models;
using WpfPath = System.Windows.Shapes.Path;

namespace CustomTrigger.UI;

public static class LucideIcons
{
    public const string Version = "0.468.0";
    public const string License = "ISC";

    public static Geometry Geometry(string iconName)
    {
        string resourceKey = $"Lucide.{iconName}";
        if (Application.Current?.TryFindResource(resourceKey) is Geometry geometry)
        {
            return geometry;
        }
        throw new InvalidOperationException($"Lucide icon is not integrated: {iconName}");
    }

    public static WpfPath Create(string iconName, double size, Brush stroke,
        double strokeThickness = 1.75)
    {
        return new WpfPath
        {
            Data = Geometry(iconName),
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            Fill = Brushes.Transparent,
            Stroke = stroke,
            StrokeThickness = strokeThickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            SnapsToDevicePixels = true,
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
    }

    public static string TriggerIcon(string type) => type switch
    {
        RuleTypes.Usb => "usb",
        RuleTypes.Wifi => "wifi",
        RuleTypes.Time => "clock",
        RuleTypes.App => "app-window",
        RuleTypes.Hotkey => "keyboard",
        RuleTypes.ProcessStart => "circle-play",
        RuleTypes.ProcessStop => "square",
        RuleTypes.Boot => "power",
        RuleTypes.Idle => "timer",
        RuleTypes.SessionLock => "lock",
        RuleTypes.AudioDevice => "volume-2",
        RuleTypes.PowerSource => "battery-charging",
        RuleTypes.FolderChange => "folder-open",
        _ => "plus"
    };

    public static string BlockIcon(string type) => type switch
    {
        RuleTypes.OpenFolder => "folder-open",
        RuleTypes.OpenFile => "file",
        RuleTypes.RunProgram => "terminal",
        RuleTypes.Notify => "bell",
        RuleTypes.LockScreen => "lock",
        RuleTypes.Mute => "volume-2",
        RuleTypes.Power => "power",
        RuleTypes.FileOp => "copy",
        RuleTypes.WriteFile => "file-text",
        RuleTypes.Clipboard => "clipboard",
        RuleTypes.PlaySound => "speaker",
        RuleTypes.Dialog => "message-square",
        RuleTypes.Wait => "timer",
        RuleTypes.Repeat => "repeat",
        RuleTypes.ForEach => "list-ordered",
        RuleTypes.If => "git-branch",
        RuleTypes.Menu => "list",
        RuleTypes.Stop => "square",
        RuleTypes.Skip => "skip-forward",
        RuleTypes.SetVar => "braces",
        RuleTypes.Text => "type",
        RuleTypes.Number => "hash",
        RuleTypes.List => "list",
        RuleTypes.Dictionary => "braces",
        RuleTypes.GetItem => "list-ordered",
        RuleTypes.Count => "hash",
        RuleTypes.GetKey => "braces",
        RuleTypes.ParseJson => "code",
        RuleTypes.RegexBlock => "regex",
        RuleTypes.StringOp => "text-cursor",
        _ => "code"
    };

    public static string TemplateIcon(string icon) => icon switch
    {
        RuleTypes.Usb or "USB" => "usb",
        RuleTypes.Wifi => "wifi",
        RuleTypes.Time => "clock",
        RuleTypes.App => "app-window",
        RuleTypes.Hotkey or "hotkey" => "keyboard",
        _ => "layout-template"
    };
}
