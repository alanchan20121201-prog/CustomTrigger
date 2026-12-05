using System.Windows;
using System.Windows.Media;
using MediaColor = System.Windows.Media.Color;

namespace CustomTrigger.UI;

public sealed record RuleAccent(string Name, MediaColor Foreground,
    MediaColor TintStart, MediaColor TintEnd);

public static class RuleVisualPalette
{
    public static IReadOnlyList<RuleAccent> Accents { get; } =
    [
        new("blue", MediaColor.FromRgb(0x25, 0x63, 0xEB),
            MediaColor.FromRgb(0xEA, 0xF1, 0xFF), MediaColor.FromRgb(0xF8, 0xFB, 0xFF)),
        new("cyan", MediaColor.FromRgb(0x0E, 0x74, 0x90),
            MediaColor.FromRgb(0xE6, 0xF5, 0xF8), MediaColor.FromRgb(0xF7, 0xFD, 0xFE)),
        new("purple", MediaColor.FromRgb(0x6D, 0x4A, 0xD8),
            MediaColor.FromRgb(0xF1, 0xED, 0xFF), MediaColor.FromRgb(0xFB, 0xFA, 0xFF)),
        new("amber", MediaColor.FromRgb(0xB4, 0x53, 0x09),
            MediaColor.FromRgb(0xFD, 0xF3, 0xE4), MediaColor.FromRgb(0xFF, 0xFD, 0xF9)),
        new("green", MediaColor.FromRgb(0x0F, 0x7A, 0x52),
            MediaColor.FromRgb(0xE8, 0xF6, 0xEF), MediaColor.FromRgb(0xF9, 0xFD, 0xFB))
    ];

    public static RuleAccent For(string stableId)
    {
        uint hash = 2166136261;
        foreach (char character in stableId)
        {
            hash ^= character;
            hash *= 16777619;
        }
        return Accents[(int)(hash % (uint)Accents.Count)];
    }

    public static LinearGradientBrush Gradient(RuleAccent accent, bool paused = false)
    {
        MediaColor start = paused
            ? MediaColor.FromRgb(0xF1, 0xF3, 0xF7)
            : accent.TintStart;
        MediaColor end = paused
            ? MediaColor.FromRgb(0xF1, 0xF3, 0xF7)
            : accent.TintEnd;
        return new LinearGradientBrush(start, end, new Point(0, 0), new Point(1, 1));
    }
}
