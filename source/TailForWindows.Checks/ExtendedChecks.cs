using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using TailForWindows;

internal static partial class Program
{
    private static void ExtendedChecks()
    {
        Test("Legacy code pages by name and number; explicit BOMless UTF-16", () =>
        {
            foreach (string name in new[] { "windows-1252", "850", "1200", "1201" })
            {
                string p = Path.Combine(root, "encoding-" + name);
                var encoding = FileEncodings.Get(name);
                System.IO.File.WriteAllBytes(p, encoding.GetBytes("café\n"));
                Equal("café\n", new TailReader(p, 500, name).Poll().Text);
                Equal("café\n", TailReader.ReadPage(p, 0, name).Text);
            }
        });
        Test("Sequential pages preserve split UTF-8 and UTF-16 characters", () =>
        {
            foreach (var encoding in new Encoding[] { Utf8, Encoding.Unicode, Encoding.BigEndianUnicode, Encoding.UTF32 })
            {
                string expected = new string('a', TailReader.PageBytes / (encoding.CodePage == 65001 ? 1 : encoding.CodePage == 12000 ? 4 : 2) - 1) + "😀é\n" + new string('b', TailReader.PageBytes) + "end";
                string p = Path.Combine(root, "pages-" + encoding.CodePage);
                System.IO.File.WriteAllBytes(p, encoding.GetBytes(expected));
                var actual = new StringBuilder(); long offset = 0;
                for (int i = 0; i < 10; i++)
                {
                    var page = TailReader.ReadPage(p, offset, encoding.WebName);
                    actual.Append(page.Text);
                    True(page.Position > offset); offset = page.Position;
                    if (offset == page.Length) break;
                }
                Equal(new FileInfo(p).Length, offset); Equal(expected, actual.ToString());
            }
        });
        Test("Literal, regex and exclusion filters; invalid regex rejected", () =>
        {
            True(new LineFilter("ERROR", false).Matches("error: bad"));
            True(!new LineFilter("a.b", false).Matches("axb"));
            True(new LineFilter("^(error|warn)\\b", true).Matches("WARN hello"));
            True(!new LineFilter("error", true, true).Matches("ERROR hello"));
            True(new LineFilter("", false, true).Matches("anything"));
            Throws<ArgumentException>(() => new LineFilter("[", true));
            Throws<NotSupportedException>(() => new LineFilter("(?<=x)y", true));
        });
        Test("Settings persist exact rules, colors, workspace and appearance", () =>
        {
            var store = new SettingsStore(Path.Combine(root, "persist.json"));
            var data = new AppSettings {Rules = [new("oops", "#12AB34")], OpenFiles = ["C:\\a.txt"], RecentFiles = ["C:\\b.txt"], RefreshMilliseconds = 250, FontFamily = "Consolas", FontSize = 18, Wrap = true, Encoding = "1252", InitialLines = 1000, AutoScroll = false};
            store.Save(data);
            var saved = new SettingsStore(store.Path).Load();
            Equal(data.Rules[0], saved.Rules[0]); Equal(data.OpenFiles[0], saved.OpenFiles[0]);
            Equal(data.RecentFiles[0], saved.RecentFiles[0]); Equal(250, saved.RefreshMilliseconds);
            Equal(18d, saved.FontSize); True(saved.Wrap); True(!saved.AutoScroll); Equal("1252", saved.Encoding); Equal(1000, saved.InitialLines);
            True(WordHighlighter.ValidColor("CornflowerBlue")); True(!WordHighlighter.ValidColor("not-a-color"));
        });
        Test("Corrupt settings are preserved without overwriting", () =>
        {
            string p = File("broken-settings.json", "{broken");
            var window = new MainWindow(p);
            try { True(!window.SaveSettings()); Equal("{broken", System.IO.File.ReadAllText(p)); }
            finally { window.Close(); }
            Equal("{broken", System.IO.File.ReadAllText(p));
        });
        Test("Headless WPF: independent tabs, filter, navigation and restored workspace", () =>
        {
            string p = File("tabs-one.log", "INFO ready\nERROR one\nwarning two\nERROR three\n");
            string q = File("tabs-two.log", "second file\n");
            string settings = Path.Combine(root, "tabs-settings.json");
            var window = new MainWindow(settings);
            try
            {
                Pump(window.OpenFileAsync(p)); Pump(window.OpenFileAsync(q)); Equal(2, window.TabCount);
                Pump(window.OpenFileAsync(p)); Equal(2, window.TabCount);
                var tabs = (TabControl)window.FindName("FileTabs");
                var first = (LogSession)tabs.Items[0]; var second = (LogSession)tabs.Items[1];
                ((Button)window.FindName("PauseButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PumpUntil(() => !window.IsBusy); True(first.Paused);
                System.IO.File.AppendAllText(p, "one added\n", Utf8); System.IO.File.AppendAllText(q, "two added\n", Utf8);
                Pump(window.RefreshAsync()); True(!first.Text.Contains("one added")); True(second.Text.Contains("two added"));
                tabs.SelectedIndex = 1; Equal(second.Text, window.BufferText); tabs.SelectedIndex = 0;
                var filter = (TextBox)window.FindName("FilterBox"); var viewer = (ListBox)window.FindName("Viewer");
                filter.Text = "error"; window.ApplyFilter(); Equal(2, viewer.Items.Count);
                ((CheckBox)window.FindName("ExcludeBox")).IsChecked = true; window.ApplyFilter(); Equal(2, viewer.Items.Count);
                True(viewer.Items.Cast<DisplayLine>().All(l => !l.Text.Contains("ERROR")));
                ((CheckBox)window.FindName("ExcludeBox")).IsChecked = false;
                filter.Text = "^ERROR (one|three)$"; ((CheckBox)window.FindName("RegexBox")).IsChecked = true; window.ApplyFilter(); Equal(2, viewer.Items.Count);
                filter.Text = "["; window.ApplyFilter(); Equal("^ERROR (one|three)$", first.Filter);
                filter.Text = ""; window.ApplyFilter();
                Pump(window.NavigateAsync(0)); True(first.Page is not null); Equal(0L, first.Page!.Start); True(window.BufferText.Contains("one added"));
                ((CheckBox)window.FindName("WrapBox")).IsChecked = true;
                ((ComboBox)window.FindName("FontSizeBox")).SelectedItem = 18d;
                True(viewer.Items.Cast<DisplayLine>().All(l => l.Wrap == TextWrapping.Wrap));
                window.ApplyRules([new("ERROR", "#12AB34")]);
            }
            finally { window.Close(); }
            var restored = new MainWindow(settings);
            try
            {
                Pump(restored.LoadStartupAsync(["--interval", "250"])); Equal(2, restored.TabCount);
                var actual = new SettingsStore(settings).Load(); Equal(250, actual.RefreshMilliseconds);
                Equal("#12AB34", actual.Rules[0].Color); True(actual.Wrap); Equal(18d, actual.FontSize);
            }
            finally { restored.Close(); }
        });
        Test("Command-line options open multiple files and apply filter", () =>
        {
            var parsed = LaunchOptions.Parse(["--encoding", "1252", "--interval", "250", "--filter", "error|warn", "--regex", "a.txt", "b.txt"]);
            Equal(2, parsed.Files.Count); Equal("windows-1252", parsed.Encoding); Equal(250, parsed.Interval); True(parsed.Regex);
            Throws<ArgumentException>(() => LaunchOptions.Parse(["--interval", "0"]));
            Throws<ArgumentException>(() => LaunchOptions.Parse(["--filter"]));
            Equal("--literal.txt", LaunchOptions.Parse(["--", "--literal.txt"]).Files[0]);
            var window = new MainWindow(Path.Combine(root, "cli-settings.json"));
            try
            {
                Pump(window.LoadStartupAsync(["--filter", "ERROR", File("cli-a", "info\nerror a\n"), File("cli-b", "info\nerror b\n")]));
                Equal(2, window.TabCount); Equal(1, ((ListBox)window.FindName("Viewer")).Items.Count);
            }
            finally { window.Close(); }
        });
        Test("Export stores displayed rows as UTF-8 and protects input", () =>
        {
            string source = File("export-source", "keep original\n"); string output = Path.Combine(root, "export.txt");
            Pump(FileOperations.ExportAsync(["ERROR café", "WARN 😀"], output, [source], CancellationToken.None));
            Equal("ERROR café" + Environment.NewLine + "WARN 😀" + Environment.NewLine, System.IO.File.ReadAllText(output));
            Equal("keep original\n", System.IO.File.ReadAllText(source));
            Throws<IOException>(() => Pump(FileOperations.ExportAsync(["bad"], source, [source], CancellationToken.None)));
            Equal("keep original\n", System.IO.File.ReadAllText(source));
        });
        Test("Merge preserves exact bytes and order; cancellation retains destination", () =>
        {
            string a = File("merge-a", "first\n"), b = File("merge-b", "second\n"), output = File("merged", "previous");
            Pump(FileOperations.MergeAsync([a, b], output, CancellationToken.None));
            True(System.IO.File.ReadAllBytes(output).SequenceEqual(System.IO.File.ReadAllBytes(a).Concat(System.IO.File.ReadAllBytes(b))));
            Throws<IOException>(() => Pump(FileOperations.MergeAsync([a, b], a, CancellationToken.None)));
            using var canceled = new CancellationTokenSource(); canceled.Cancel();
            Throws<OperationCanceledException>(() => Pump(FileOperations.MergeAsync([a, b], output, canceled.Token)));
            Equal("first\nsecond\n", System.IO.File.ReadAllText(output));
            Throws<OperationCanceledException>(() => Pump(FileOperations.ExportAsync([], output, [], canceled.Token)));
            Equal("first\nsecond\n", System.IO.File.ReadAllText(output));
            Equal(0, Directory.GetFiles(root, "*.tmp").Length);
        });
        LargeFileChecks();
    }
}
