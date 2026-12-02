using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace TailForWindows;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private TailReader? reader;
    private bool paused, busy, closed;
    private long fileLength;
    private string fileEncoding = "UTF-8";
    private bool bounded;
    private string text = "";
    private int searchCursor;
    private IReadOnlyList<HighlightRule> rules = [];
    internal string BufferText => text;
    internal bool IsBusy => busy;

    public MainWindow()
    {
        InitializeComponent();
        timer.Tick += async (_, _) => await RefreshAsync();
        Closed += (_, _) => { closed = true; timer.Stop(); };
        timer.Start();
    }

    private async void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Follow a text file",
            Filter = "All files (*.*)|*.*|Text and logs (*.txt;*.log)|*.txt;*.log|JSON and XML (*.json;*.xml)|*.json;*.xml",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == true) await OpenFileAsync(dialog.FileName);
    }

    internal async Task OpenFileAsync(string path)
    {
        int count = int.Parse((string)((ComboBoxItem)LineCount.SelectedItem).Tag);
        reader = new TailReader(path, count);
        PathBox.Text = reader.Path;
        PathBox.ToolTip = reader.Path;
        Title = $"{System.IO.Path.GetFileName(path)} — Tail for Windows";
        text = "";
        searchCursor = 0;
        Viewer.ItemsSource = null;
        EmptyState.Visibility = Visibility.Collapsed;
        paused = false;
        bounded = false;
        PauseButton.Content = "Pause";
        PauseButton.IsEnabled = true;
        fileLength = 0;
        fileEncoding = "Detecting";
        SetState("Opening", "#1769D2", "Reading the end of the file");
        await RefreshAsync();
    }

    internal async Task RefreshAsync()
    {
        if (reader is null || busy || paused || closed) return;
        var selected = reader;
        busy = true;
        try
        {
            var result = await Task.Run(selected.Poll);
            if (closed || selected != reader) return;
            fileLength = result.Length;
            fileEncoding = result.EncodingName;
            if (result.Reset || result.Text.Length > 0)
            {
                string combined = (result.Reset ? "" : text) + result.Text;
                string limited = TextWindow.Bound(combined);
                int removed = combined.Length - limited.Length;
                bounded = result.Reset ? result.Windowed || removed > 0 : bounded || removed > 0;
                text = limited;
                searchCursor = result.Reset ? 0 : Math.Clamp(searchCursor - removed, 0, text.Length);
                RenderLines(result.Reset, combined.AsSpan(0, removed).Count('\n'));
                ActivityLabel.Text = $"{DateTime.Now:HH:mm:ss}  {(result.Reset ? result.Reason : "New text received")}" +
                    (bounded ? "  ·  Older content is outside the retained buffer." : "");
            }
            UpdateStats();
            SetState(paused ? "Paused" : "Following", paused ? "#B67B16" : "#18845A",
                paused ? "Resume to catch up" : result.Position < result.Length ? "Catching up…" : "Watching for new text");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (selected == reader && !closed)
            {
                SetState("Waiting", "#B67B16", "File unavailable · retrying automatically");
                ActivityLabel.Text = ex.Message;
            }
        }
        finally { busy = false; }
    }

    private void RenderLines(bool reset = false, int removedLines = 0)
    {
        var scroll = FindScroll(Viewer);
        double vertical = scroll?.VerticalOffset ?? 0, horizontal = scroll?.HorizontalOffset ?? 0;
        int selected = Viewer.SelectedIndex;
        var split = text.Split('\n');
        int count = split.Length - (text.EndsWith('\n') ? 1 : 0);
        if (text.Length == 0) count = 0;
        var lines = new DisplayLine[count];
        for (int i = 0; i < count; i++) lines[i] = new DisplayLine(i + 1, split[i].TrimEnd('\r'), rules);
        Viewer.ItemsSource = lines;
        if (AutoScroll.IsChecked == true && count > 0)
            Viewer.ScrollIntoView(lines[^1]);
        else
        {
            Viewer.SelectedIndex = reset || selected < removedLines ? -1 : Math.Min(selected - removedLines, count - 1);
            scroll?.ScrollToVerticalOffset(reset ? 0 : Math.Max(0, vertical - removedLines));
            scroll?.ScrollToHorizontalOffset(horizontal);
        }
    }

    private static ScrollViewer? FindScroll(DependencyObject node)
    {
        if (node is ScrollViewer scroll) return scroll;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            if (FindScroll(VisualTreeHelper.GetChild(node, i)) is { } found) return found;
        return null;
    }

    private void UpdateStats() => StatsLabel.Text =
        $"{Viewer.Items.Count:N0} buffer lines  ·  {fileEncoding}  ·  {Size(fileLength)}  ·  500 ms";

    private static string Size(long bytes) => bytes >= 1024 * 1024
        ? $"{bytes / (1024d * 1024):0.0} MB" : bytes >= 1024 ? $"{bytes / 1024d:0.0} KB" : $"{bytes} B";

    private void SetState(string state, string color, string message)
    {
        StateLabel.Text = state;
        StateDot.Fill = (Brush)new BrushConverter().ConvertFromString(color)!;
        StatusLabel.Text = "·  " + message;
    }

    private async void Pause_Click(object sender, RoutedEventArgs e)
    {
        // Wait for the current bounded read before announcing a frozen view.
        PauseButton.IsEnabled = false;
        paused = !paused;
        while (busy && !closed) await Task.Delay(10);
        if (closed) return;
        PauseButton.IsEnabled = true;
        PauseButton.Content = paused ? "Resume" : "Pause";
        SetState(paused ? "Paused" : "Following", paused ? "#B67B16" : "#18845A",
            paused ? "Resume to catch up" : "Watching for new text");
        if (!paused) await RefreshAsync();
    }

    private void AutoScroll_Changed(object sender, RoutedEventArgs e)
    {
        if (Viewer is not null && AutoScroll.IsChecked == true && Viewer.Items.Count > 0)
            Viewer.ScrollIntoView(Viewer.Items[Viewer.Items.Count - 1]);
    }

    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        if (NextButton is null) return;
        searchCursor = 0;
        NextButton.IsEnabled = PreviousButton.IsEnabled = SearchBox.Text.Length > 0;
    }

    private void Next_Click(object sender, RoutedEventArgs e) => Find(false);
    private void Previous_Click(object sender, RoutedEventArgs e) => Find(true);

    internal void Find(bool previous)
    {
        string query = SearchBox.Text;
        if (query.Length == 0 || text.Length == 0) return;
        int index;
        if (previous)
        {
            int before = searchCursor - query.Length - 1;
            index = before >= 0 ? text.LastIndexOf(query, Math.Min(before, text.Length - 1), StringComparison.OrdinalIgnoreCase) : -1;
            if (index < 0) index = text.LastIndexOf(query, StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            index = text.IndexOf(query, Math.Min(text.Length, searchCursor), StringComparison.OrdinalIgnoreCase);
            if (index < 0) index = text.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        }
        if (index < 0) { ActivityLabel.Text = $"No match for “{query}” in the displayed buffer."; return; }
        searchCursor = index + query.Length;
        int line = text.AsSpan(0, index).Count('\n');
        AutoScroll.IsChecked = false;
        Viewer.SelectedIndex = line;
        Viewer.ScrollIntoView(Viewer.Items[line]);
        ActivityLabel.Text = $"Found “{query}” on buffer line {line + 1:N0}  ·  Search wraps.";
    }

    private void Highlight_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new HighlightWindow(rules) { Owner = this };
        if (dialog.ShowDialog() == true) ApplyRules(dialog.Result);
    }

    internal void ApplyRules(IReadOnlyList<HighlightRule> value)
    {
        rules = value;
        HighlightButton.Content = rules.Count == 0 ? "Highlight words…" : $"Highlight words ({rules.Count})";
        RenderLines();
        ActivityLabel.Text = $"{rules.Count} highlight rules applied · case-insensitive · retained for this app session.";
    }

    private void Copy_Click(object sender, RoutedEventArgs e) => CopyLines();
    private void CopyLines()
    {
        var selected = Viewer.SelectedItems.Cast<DisplayLine>().OrderBy(l => l.Number).Select(l => l.Text);
        string value = string.Join(Environment.NewLine, selected);
        if (value.Length == 0) return;
        try { Clipboard.SetText(value); }
        catch (System.Runtime.InteropServices.COMException) { ActivityLabel.Text = "Clipboard is busy. Try copying again."; }
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.O)
        { Browse_Click(this, new RoutedEventArgs()); e.Handled = true; }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F)
        { SearchBox.Focus(); SearchBox.SelectAll(); e.Handled = true; }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.C && Viewer.IsKeyboardFocusWithin)
        { CopyLines(); e.Handled = true; }
        else if (e.Key == Key.F3 || (e.Key == Key.Enter && SearchBox.IsKeyboardFocusWithin))
        { Find(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)); e.Handled = true; }
    }
}
