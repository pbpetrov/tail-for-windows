using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;

namespace TailForWindows;

public sealed class EditableRule
{
    public string Word { get; set; } = "";
    public string Color { get; set; } = WordHighlighter.Palette[0].Color;
    public IReadOnlyList<ColorChoice> Palette => WordHighlighter.Palette;
}

public partial class HighlightWindow : Window
{
    private readonly ObservableCollection<EditableRule> items;
    internal IReadOnlyList<HighlightRule> Result { get; private set; } = [];

    internal HighlightWindow(IReadOnlyList<HighlightRule> rules)
    {
        InitializeComponent();
        items = new(rules.Select(r => new EditableRule { Word = r.Word, Color = r.Color }));
        RulesGrid.ItemsSource = items;
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        if (items.Count >= 32) { Message.Text = "Up to 32 highlight rules are supported."; return; }
        var rule = new EditableRule { Color = WordHighlighter.Palette[items.Count % WordHighlighter.Palette.Length].Color };
        items.Add(rule);
        RulesGrid.SelectedItem = rule;
        RulesGrid.ScrollIntoView(rule);
        RulesGrid.CurrentCell = new DataGridCellInfo(rule, RulesGrid.Columns[0]);
        RulesGrid.Focus();
        RulesGrid.BeginEdit();
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (RulesGrid.SelectedItem is EditableRule rule) items.Remove(rule);
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        RulesGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        RulesGrid.CommitEdit(DataGridEditingUnit.Row, true);
        var nonempty = items.Where(r => !string.IsNullOrWhiteSpace(r.Word)).ToArray();
        if (nonempty.Any(r => r.Word.Contains('\n') || r.Word.Contains('\r') || r.Word.Length > 200))
        { Message.Text = "Use one line per phrase, up to 200 characters."; return; }
        if (nonempty.GroupBy(r => r.Word, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
        { Message.Text = "Use each word once; matching ignores case."; return; }
        if (nonempty.Any(r => !WordHighlighter.ValidColor(r.Color))) { Message.Text = "Enter a named color or #RRGGBB, for example #FF3B30."; return; }
        Result = nonempty.Select(r => new HighlightRule(r.Word, r.Color)).ToArray();
        DialogResult = true;
    }
}
