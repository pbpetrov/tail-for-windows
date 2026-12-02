using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace TailForWindows;

public sealed record HighlightRule(string Word, string Color);
internal sealed record HighlightSpan(int Start, int Length, string Color);
public sealed record DisplayLine(int Number, string Text, IReadOnlyList<HighlightRule> Rules) { public TextWrapping Wrap { get; init; } = TextWrapping.NoWrap; }
public sealed record ColorChoice(string Name, string Color);

internal static class WordHighlighter
{
    internal static bool ValidColor(string color) { try { return ColorConverter.ConvertFromString(color) is Color; } catch { return false; } }
    internal static readonly ColorChoice[] Palette =
    [
        new("Red", "#B42318"), new("Orange", "#A54100"), new("Gold", "#856300"),
        new("Green", "#167344"), new("Blue", "#175CD3"), new("Purple", "#6938B7"),
        new("Magenta", "#A21C7D"), new("Teal", "#007C83")
    ];

    internal static List<HighlightSpan> Find(string text, IReadOnlyList<HighlightRule> rules)
    {
        var spans = new List<HighlightSpan>();
        int cursor = 0;
        while (cursor < text.Length)
        {
            int earliest = int.MaxValue;
            HighlightRule? best = null;
            foreach (var rule in rules)
            {
                if (string.IsNullOrWhiteSpace(rule.Word)) continue;
                int index = text.IndexOf(rule.Word, cursor, StringComparison.OrdinalIgnoreCase);
                if (index >= 0 && (index < earliest || (index == earliest && rule.Word.Length > (best?.Word.Length ?? 0))))
                { earliest = index; best = rule; }
            }
            if (best is null) break;
            spans.Add(new HighlightSpan(earliest, best.Word.Length, best.Color));
            cursor = earliest + best.Word.Length;
        }
        return spans;
    }
}

public sealed class HighlightedLine : TextBlock
{
    public static readonly DependencyProperty LineProperty = DependencyProperty.Register(
        nameof(Line), typeof(DisplayLine), typeof(HighlightedLine), new PropertyMetadata(null, Changed));
    public DisplayLine? Line { get => (DisplayLine?)GetValue(LineProperty); set => SetValue(LineProperty, value); }
    private static readonly Dictionary<string, Brush> brushes = [];

    private static void Changed(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        var control = (HighlightedLine)element;
        control.Inlines.Clear();
        if (args.NewValue is not DisplayLine line) return;
        int cursor = 0;
        foreach (var span in WordHighlighter.Find(line.Text, line.Rules))
        {
            if (span.Start > cursor) control.Inlines.Add(new Run(line.Text[cursor..span.Start]));
            if (!brushes.TryGetValue(span.Color, out var brush))
            {
                brush = (Brush)new BrushConverter().ConvertFromString(span.Color)!;
                brush.Freeze();
                brushes[span.Color] = brush;
            }
            control.Inlines.Add(new Run(line.Text.Substring(span.Start, span.Length)) { Foreground = brush, FontWeight = FontWeights.SemiBold });
            cursor = span.Start + span.Length;
        }
        if (cursor < line.Text.Length) control.Inlines.Add(new Run(line.Text[cursor..]));
        if (line.Text.Length == 0) control.Inlines.Add(new Run(" "));
    }
}
