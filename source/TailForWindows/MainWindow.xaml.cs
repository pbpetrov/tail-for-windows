using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace TailForWindows;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer timer = new();
    private readonly ObservableCollection<LogSession> sessions = [];
    private readonly SettingsStore store;
    private AppSettings settings = new();
    private LogSession? active;
    private bool initializing = true, closed, savingDisabled;
    private CancellationTokenSource? operation;
    internal string BufferText => active?.Page?.Text ?? active?.Text ?? "";
    internal bool IsBusy => sessions.Any(s => s.Busy);
    internal int TabCount => sessions.Count;
    internal string SettingsPath => store.Path;

    public MainWindow() : this(System.IO.Path.Combine(AppContext.BaseDirectory, "settings.json")) { }
    internal MainWindow(string settingsPath)
    {
        store = new SettingsStore(settingsPath);
        InitializeComponent();
        string? warning = null;
        try { settings = store.Load(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException)
        { savingDisabled = true; warning = "Could not load settings; original file preserved. " + ex.Message; }
        FileTabs.ItemsSource = sessions;
        EncodingBox.ItemsSource = FileEncodings.Choices;
        EncodingBox.Text = settings.Encoding;
        FontBox.ItemsSource = Fonts.SystemFontFamilies.Select(f => f.Source).OrderBy(f => f).ToArray();
        FontBox.SelectedItem = settings.FontFamily;
        FontSizeBox.ItemsSource = new double[] {8,10,12,14,16,18,20,24,28,32,40,48};
        FontSizeBox.SelectedItem = settings.FontSize;
        SelectTag(RefreshRate, settings.RefreshMilliseconds);
        SelectTag(LineCount, settings.InitialLines);
        AutoScroll.IsChecked = settings.AutoScroll;
        WrapBox.IsChecked = settings.Wrap;
        RefreshRecent();
        initializing = false;
        ApplyAppearance();
        timer.Interval = TimeSpan.FromMilliseconds(settings.RefreshMilliseconds);
        timer.Tick += async (_, _) => await RefreshAsync();
        Closing += (_, _) => { SaveSettings(); closed = true; operation?.Cancel(); timer.Stop(); foreach (var s in sessions) s.Closed = true; };
        timer.Start();
        if (warning is not null) ActivityLabel.Text = warning;
    }

    internal async Task LoadStartupAsync(string[] args)
    {
        var options = LaunchOptions.Parse(args);
        var paths = options.Files.Count > 0 ? options.Files.ToArray() : settings.OpenFiles.ToArray();
        if (options.Interval is int interval) { settings.RefreshMilliseconds = interval; SelectTag(RefreshRate, interval); timer.Interval = TimeSpan.FromMilliseconds(interval); }
        if (options.Encoding is not null) { settings.Encoding = options.Encoding; EncodingBox.Text = options.Encoding; }
        foreach (string path in paths)
        {
            await TryOpenAsync(path);
            if (active is not null && options.Filter is not null)
            { FilterBox.Text = options.Filter; RegexBox.IsChecked = options.Regex; ApplyFilter(); }
        }
    }
    private static void SelectTag(ComboBox box, int value)
    {
        var item = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag?.ToString() == value.ToString(CultureInfo.InvariantCulture));
        if (item is null) { item = new ComboBoxItem {Content = value + " ms", Tag = value.ToString(CultureInfo.InvariantCulture)}; box.Items.Add(item); }
        box.SelectedItem = item;
    }

    private async void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog {Title = "Open files in tabs", Filter = "All files (*.*)|*.*", Multiselect = true, CheckFileExists = true};
        if (dialog.ShowDialog(this) == true) foreach (string path in dialog.FileNames) await TryOpenAsync(path);
    }
    private async Task TryOpenAsync(string path)
    {
        try { await OpenFileAsync(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { ActivityLabel.Text = ex.Message; }
    }
    internal async Task OpenFileAsync(string path)
    {
        string full = System.IO.Path.GetFullPath(path);
        var existing = sessions.FirstOrDefault(s => string.Equals(s.Path, full, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) { FileTabs.SelectedItem = existing; return; }
        var session = new LogSession(full, settings.InitialLines, settings.Encoding);
        sessions.Add(session);
        FileTabs.SelectedItem = session;
        settings.RecentFiles.RemoveAll(p => string.Equals(p, full, StringComparison.OrdinalIgnoreCase));
        settings.RecentFiles.Insert(0, full);
        settings.RecentFiles = settings.RecentFiles.Take(20).ToList();
        RefreshRecent(); SaveSettings();
        await RefreshSessionAsync(session);
    }
    private void RefreshRecent()
    {
        RecentFiles.ItemsSource = settings.RecentFiles.ToArray();
        RecentFiles.SelectedIndex = -1; RecentFiles.Text = "Recent files";
    }
    private async void Recent_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!initializing && RecentFiles.SelectedItem is string path)
        { RecentFiles.SelectedIndex = -1; await TryOpenAsync(path); }
    }
    internal Task RefreshAsync() => Task.WhenAll(sessions.Where(s => !s.Busy && !s.Paused).Select(RefreshSessionAsync).ToArray());
    private async Task RefreshSessionAsync(LogSession session)
    {
        if (closed || session.Closed || session.Busy || session.Paused) return;
        var reader = session.Reader;
        session.Busy = true;
        try
        {
            var result = await Task.Run(reader.Poll);
            if (closed || session.Closed || reader != session.Reader) return;
            session.Length = result.Length; session.Position = result.Position; session.EncodingName = result.EncodingName;
            session.Status = session.Paused ? "Paused" : result.Position < result.Length ? "Catching up" : "Following";
            if (result.Reset || result.Text.Length > 0)
            {
                string combined = (result.Reset ? "" : session.Text) + result.Text;
                session.Text = TextWindow.Bound(combined);
                int removed = combined.Length - session.Text.Length;
                if (session == active && session.Page is null)
                {
                    RenderLines(result.Reset, combined.AsSpan(0, removed).Count('\n'));
                    ActivityLabel.Text = $"{DateTime.Now:HH:mm:ss}  {(result.Reset ? result.Reason : "New text")} · Use file navigation for older content.";
                }
                else session.MarkUnread(true);
            }
            if (session == active) UpdateStatus();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!session.Closed && reader == session.Reader)
            {
                session.Status = session.Paused ? "Paused" : "Waiting";
                if (session == active) { UpdateStatus(); ActivityLabel.Text = ex.Message; }
            }
        }
        finally { session.Busy = false; }
    }

    private void Tab_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (initializing || !ReferenceEquals(e.Source, FileTabs)) return;
        active = FileTabs.SelectedItem as LogSession;
        initializing = true;
        FilterBox.Text = active?.Filter ?? ""; SearchBox.Text = active?.Search ?? "";
        RegexBox.IsChecked = active?.Regex ?? false; ExcludeBox.IsChecked = active?.Exclude ?? false;
        EncodingBox.Text = active?.EncodingChoice ?? settings.Encoding;
        initializing = false;
        NextButton.IsEnabled = PreviousButton.IsEnabled = SearchBox.Text.Length > 0;
        active?.MarkUnread(false);
        RenderLines(true); UpdateStatus();
    }
    private void CloseTab_Click(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).Tag is not LogSession session) return;
        session.Closed = true; session.NavigationVersion++;
        sessions.Remove(session);
        if (FileTabs.SelectedIndex < 0 && sessions.Count > 0) FileTabs.SelectedIndex = 0;
        SaveSettings();
    }

    private void RenderLines(bool reset = false, int removedLines = 0)
    {
        var scroll = FindScroll(Viewer);
        double vertical = scroll?.VerticalOffset ?? 0, horizontal = scroll?.HorizontalOffset ?? 0;
        int selected = Viewer.SelectedIndex;
        var result = new List<DisplayLine>();
        if (active is not null)
        {
            try
            {
                var filter = new LineFilter(active.Filter, active.Regex, active.Exclude);
                string text = BufferText;
                var split = text.Split('\n');
                int count = text.Length == 0 ? 0 : split.Length - (text.EndsWith('\n') ? 1 : 0);
                for (int i = 0; i < count; i++)
                {
                    string line = split[i].TrimEnd('\r');
                    if (filter.Matches(line)) result.Add(new DisplayLine(i + 1, line, settings.Rules) {Wrap = settings.Wrap ? TextWrapping.Wrap : TextWrapping.NoWrap});
                }
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or RegexMatchTimeoutException)
            { ActivityLabel.Text = "Filter error: " + ex.Message; return; }
        }
        Viewer.ItemsSource = result;
        EmptyState.Visibility = sessions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (active?.Page is null && AutoScroll.IsChecked == true && result.Count > 0) Viewer.ScrollIntoView(result[^1]);
        else
        {
            Viewer.SelectedIndex = reset || selected < removedLines ? -1 : Math.Min(selected - removedLines, result.Count - 1);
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
    private void UpdateStatus()
    {
        PauseButton.IsEnabled = active is not null;
        PauseButton.Content = active?.Paused == true ? "Resume" : "Pause";
        PathBox.Text = active?.Path ?? "Browse or drop files to start following";
        PathBox.ToolTip = PathBox.Text;
        Title = active is null ? "Tail for Windows 2" : $"{System.IO.Path.GetFileName(active.Path)} — Tail for Windows 2";
        StateLabel.Text = active?.Page is not null ? "Browsing" : active?.Status ?? "Ready";
        StatusLabel.Text = active?.Page is not null ? "Page fragments may begin/end inside a line" : active?.Paused == true ? "Resume to catch up" : "Following every open, unpaused tab";
        StatsLabel.Text = active is null ? "" : $"{Viewer.Items.Count:N0} shown rows · {active.EncodingName} · {Size(active.Length)}";
        PageLabel.Text = active?.Page is { } p ? $"Bytes {p.Start:N0}–{p.Position:N0} / {p.Length:N0}" : "Live tail";
    }
    private static string Size(long bytes)
    {
        string[] units = ["B","KiB","MiB","GiB","TiB","PiB","EiB"];
        decimal value = bytes; int unit = 0;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
        return $"{value:0.##} {units[unit]}";
    }
    private async void Pause_Click(object sender, RoutedEventArgs e)
    {
        if (active is not { } session) return;
        session.Paused = !session.Paused; PauseButton.IsEnabled = false;
        while (session.Busy && !closed) await Task.Delay(10);
        session.Status = session.Paused ? "Paused" : "Following";
        if (!closed) UpdateStatus();
        if (!session.Paused) await RefreshSessionAsync(session);
    }
    private void AutoScroll_Changed(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        settings.AutoScroll = AutoScroll.IsChecked == true;
        if (settings.AutoScroll && Viewer.Items.Count > 0) Viewer.ScrollIntoView(Viewer.Items[Viewer.Items.Count - 1]);
        SaveSettings();
    }
    private void Settings_Changed(object sender, RoutedEventArgs e)
    {
        if (initializing) return;
        if (RefreshRate.SelectedItem is ComboBoxItem refresh) settings.RefreshMilliseconds = int.Parse(refresh.Tag.ToString()!);
        if (LineCount.SelectedItem is ComboBoxItem lines) settings.InitialLines = int.Parse(lines.Tag.ToString()!);
        if (FontBox.SelectedItem is string font) settings.FontFamily = font;
        if (FontSizeBox.SelectedItem is double size) settings.FontSize = size;
        settings.Wrap = WrapBox.IsChecked == true;
        timer.Interval = TimeSpan.FromMilliseconds(settings.RefreshMilliseconds);
        ApplyAppearance(); RenderLines(); SaveSettings();
    }
    private void ApplyAppearance()
    {
        Viewer.FontFamily = new FontFamily(settings.FontFamily); Viewer.FontSize = settings.FontSize;
        ScrollViewer.SetHorizontalScrollBarVisibility(Viewer, settings.Wrap ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto);
        HighlightButton.Content = settings.Rules.Count == 0 ? "Highlight words…" : $"Highlight words ({settings.Rules.Count})";
    }
    private async void Encoding_Click(object sender, RoutedEventArgs e)
    {
        string choice = EncodingBox.Text.Trim();
        try
        {
            if (choice != "Auto") choice = FileEncodings.Get(choice).WebName;
            settings.Encoding = choice; EncodingBox.Text = choice;
            if (active is { } session)
            {
                session.EncodingChoice = choice; session.Reader = new TailReader(session.Path, settings.InitialLines, choice);
                session.Text = ""; session.Page = null; session.NavigationVersion++;
                while (session.Busy && !closed) await Task.Delay(10);
                bool paused = session.Paused; session.Paused = false;
                await RefreshSessionAsync(session);
                session.Paused = paused; session.Status = paused ? "Paused" : session.Status;
            }
            SaveSettings(); UpdateStatus();
        }
        catch (ArgumentException ex) { ActivityLabel.Text = "Encoding error: " + ex.Message; }
    }

    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        if (initializing || NextButton is null) return;
        if (active is not null) { active.Search = SearchBox.Text; active.SearchRow = -1; }
        NextButton.IsEnabled = PreviousButton.IsEnabled = SearchBox.Text.Length > 0;
    }
    private void Next_Click(object sender, RoutedEventArgs e) => Find(false);
    private void Previous_Click(object sender, RoutedEventArgs e) => Find(true);
    internal void Find(bool previous)
    {
        if (active is null || SearchBox.Text.Length == 0 || Viewer.Items.Count == 0) return;
        try
        {
            var matcher = new LineFilter(SearchBox.Text, RegexBox.IsChecked == true);
            int count = Viewer.Items.Count;
            for (int step = 1; step <= count; step++)
            {
                int origin = active.SearchRow < 0 ? (previous ? 0 : -1) : active.SearchRow;
                int index = ((origin + (previous ? -step : step)) % count + count) % count;
                if (!matcher.Matches(((DisplayLine)Viewer.Items[index]).Text)) continue;
                active.SearchRow = index; AutoScroll.IsChecked = false; Viewer.SelectedIndex = index;
                Viewer.ScrollIntoView(Viewer.Items[index]);
                ActivityLabel.Text = $"Match on view row {index + 1:N0}. Search wraps through displayed rows."; return;
            }
            ActivityLabel.Text = "No match in the current view.";
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or RegexMatchTimeoutException) { ActivityLabel.Text = "Search error: " + ex.Message; }
    }
    private void Filter_Click(object sender, RoutedEventArgs e) => ApplyFilter();
    private void ClearFilter_Click(object sender, RoutedEventArgs e) { FilterBox.Clear(); ExcludeBox.IsChecked = false; ApplyFilter(); }
    private void Regex_Changed(object sender, RoutedEventArgs e) { if (!initializing) ApplyFilter(); }
    internal void ApplyFilter()
    {
        if (active is null) return;
        try
        {
            _ = new LineFilter(FilterBox.Text, RegexBox.IsChecked == true, ExcludeBox.IsChecked == true);
            active.Filter = FilterBox.Text; active.Regex = RegexBox.IsChecked == true; active.Exclude = ExcludeBox.IsChecked == true; active.SearchRow = -1;
            RenderLines(true); UpdateStatus(); ActivityLabel.Text = "Filter applied to the current page or live buffer.";
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { ActivityLabel.Text = "Filter not applied: " + ex.Message; }
    }

    private async void Beginning_Click(object sender, RoutedEventArgs e) => await NavigateAsync(0);
    private async void PreviousPage_Click(object sender, RoutedEventArgs e)
    {
        if (active?.Page is not { } page) { await NavigateAsync(Math.Max(0, (active?.Position ?? 0) - TailReader.PageBytes)); return; }
        long offset = active.PageHistory.Count > 0 ? active.PageHistory[^1] : Math.Max(0, page.Start - TailReader.PageBytes);
        if (active.PageHistory.Count > 0) active.PageHistory.RemoveAt(active.PageHistory.Count - 1);
        await NavigateAsync(offset, false);
    }
    private async void NextPage_Click(object sender, RoutedEventArgs e)
    { if (active?.Page is { } page && page.Position < page.Length) await NavigateAsync(page.Position); }
    private async void Go_Click(object sender, RoutedEventArgs e)
    {
        if (active is null) return;
        try
        {
            string value = OffsetBox.Text.Trim();
            long offset = value.EndsWith('%') ? WindowOffsets.FromPercent(active.Length, decimal.Parse(value[..^1], CultureInfo.InvariantCulture))
                : long.Parse(value.Replace(",", ""), CultureInfo.InvariantCulture);
            await NavigateAsync(offset);
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentOutOfRangeException)
        { ActivityLabel.Text = "Enter a byte offset from 0 to the file size, or a percentage from 0% to 100%."; }
    }
    internal async Task NavigateAsync(long offset, bool remember = true)
    {
        if (active is not { } session) return;
        int version = ++session.NavigationVersion;
        var oldPage = session.Page;
        try
        {
            var page = await Task.Run(() => TailReader.ReadPage(session.Path, Math.Max(0, offset), session.EncodingChoice));
            if (session.Closed || version != session.NavigationVersion) return;
            if (remember && oldPage is not null) session.PageHistory.Add(oldPage.Start);
            if (session.PageHistory.Count > 100) session.PageHistory.RemoveAt(0);
            session.Page = page; session.Length = page.Length; session.EncodingName = page.EncodingName; session.SearchRow = -1;
            if (session == active) { RenderLines(true); UpdateStatus(); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ActivityLabel.Text = "Navigation unavailable: " + ex.Message; }
    }
    private async void Follow_Click(object sender, RoutedEventArgs e)
    {
        if (active is not { } session) return;
        session.NavigationVersion++; session.Page = null; session.PageHistory.Clear();
        session.Reader = new TailReader(session.Path, settings.InitialLines, session.EncodingChoice);
        session.Paused = false; AutoScroll.IsChecked = true;
        while (session.Busy && !closed) await Task.Delay(10);
        await RefreshSessionAsync(session);
        if (session == active) { RenderLines(); UpdateStatus(); }
    }

    private void Highlight_Click(object sender, RoutedEventArgs e)
    { var dialog = new HighlightWindow(settings.Rules) {Owner = this}; if (dialog.ShowDialog() == true) ApplyRules(dialog.Result); }
    internal void ApplyRules(IReadOnlyList<HighlightRule> rules)
    {
        settings.Rules = rules.ToList(); ApplyAppearance(); RenderLines();
        if (SaveSettings()) ActivityLabel.Text = $"{rules.Count} highlight rules applied and saved.";
    }
    internal bool SaveSettings()
    {
        if (initializing || savingDisabled) return false;
        settings.OpenFiles = sessions.Select(s => s.Path).ToList();
        try { store.Save(settings); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ActivityLabel.Text = "Could not save settings: " + ex.Message; return false; }
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (active is null) return;
        var dialog = new SaveFileDialog {Title = "Export displayed rows (UTF-8)", Filter = "Text file (*.txt)|*.txt|All files (*.*)|*.*", FileName = "tail-export.txt", OverwritePrompt = true};
        if (dialog.ShowDialog(this) != true) return;
        var lines = Viewer.Items.Cast<DisplayLine>().Select(l => l.Text).ToArray();
        var protectedPaths = sessions.Select(s => s.Path).Append(store.Path).ToArray();
        await RunOperationAsync(token => FileOperations.ExportAsync(lines, dialog.FileName, protectedPaths, token), "Export completed: " + dialog.FileName);
    }
    private async void Merge_Click(object sender, RoutedEventArgs e)
    {
        var open = new OpenFileDialog {Title = "Select files to concatenate (dialog order)", Multiselect = true, Filter = "All files (*.*)|*.*"};
        if (open.ShowDialog(this) != true) return;
        var save = new SaveFileDialog {Title = "Merge output (exact bytes, selected order)", Filter = "Log files (*.log)|*.log|All files (*.*)|*.*", FileName = "merged.log", OverwritePrompt = true};
        if (save.ShowDialog(this) != true) return;
        try { FileOperations.CheckDestination(sessions.Select(s => s.Path).Append(store.Path), save.FileName); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ActivityLabel.Text = ex.Message; return; }
        await RunOperationAsync(token => FileOperations.MergeAsync(open.FileNames, save.FileName, token), "Merge completed: " + save.FileName);
    }
    private async Task RunOperationAsync(Func<CancellationToken, Task> action, string success)
    {
        if (operation is not null) return;
        operation = new CancellationTokenSource(); CancelOperation.Visibility = Visibility.Visible;
        ExportButton.IsEnabled = MergeButton.IsEnabled = false; ActivityLabel.Text = "Working…";
        try { await action(operation.Token); ActivityLabel.Text = success; }
        catch (OperationCanceledException) { ActivityLabel.Text = "Operation canceled; no output published."; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ActivityLabel.Text = ex.Message; }
        finally { operation.Dispose(); operation = null; CancelOperation.Visibility = Visibility.Collapsed; ExportButton.IsEnabled = MergeButton.IsEnabled = true; }
    }
    private void Cancel_Click(object sender, RoutedEventArgs e) => operation?.Cancel();
    private void Window_DragOver(object sender, DragEventArgs e) { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; }
    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) foreach (string path in paths) if (!Directory.Exists(path)) await TryOpenAsync(path);
        e.Handled = true;
    }
    private void Copy_Click(object sender, RoutedEventArgs e) => CopyLines();
    private void CopyLines()
    {
        string value = string.Join(Environment.NewLine, Viewer.SelectedItems.Cast<DisplayLine>().OrderBy(l => l.Number).Select(l => l.Text));
        if (value.Length == 0) return;
        try { Clipboard.SetText(value); }
        catch (System.Runtime.InteropServices.COMException) { ActivityLabel.Text = "Clipboard is busy. Try again."; }
    }
    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.O) { Browse_Click(this, new()); e.Handled = true; }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F) { SearchBox.Focus(); SearchBox.SelectAll(); e.Handled = true; }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.C && Viewer.IsKeyboardFocusWithin) { CopyLines(); e.Handled = true; }
        else if (e.Key == Key.F3 || (e.Key == Key.Enter && SearchBox.IsKeyboardFocusWithin)) { Find(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)); e.Handled = true; }
        else if (e.Key == Key.Enter && FilterBox.IsKeyboardFocusWithin) { ApplyFilter(); e.Handled = true; }
        else if (e.Key == Key.Enter && OffsetBox.IsKeyboardFocusWithin) { Go_Click(this, new()); e.Handled = true; }
    }
}
