using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using TailForWindows;

internal static partial class Program
{
    private static string root = "";
    private static int passed, failed;
    private static readonly UTF8Encoding Utf8 = new(false);

    [STAThread]
    private static int Main(string[] args)
    {
        root = Path.Combine(args.Length > 0 ? Path.GetFullPath(args[0]) : Path.GetTempPath(), "tail-checks-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var app = new App();
        app.InitializeComponent();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        Test("Installer uses per-user settings and portable mode keeps local settings", () =>
        {
            string directory = Path.Combine(root, "settings-location");
            Directory.CreateDirectory(directory);
            Equal(Path.Combine(directory, "settings.json"), SettingsStore.DefaultPath(directory));
            System.IO.File.WriteAllText(Path.Combine(directory, "installed.mode"), "");
            Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Tail for Windows", "settings.json"), SettingsStore.DefaultPath(directory));
        });
        Test("Initial last lines, CRLF and no duplicate polling", () =>
        {
            string p = File("initial.txt", "one\r\ntwo\r\nthree\r\n");
            var reader = new TailReader(p, 2);
            var initial = reader.Poll();
            Equal("two\r\nthree\r\n", initial.Text);
            True(initial.Reset);
            Equal("", reader.Poll().Text);
            System.IO.File.AppendAllText(p, "four\n", Utf8);
            Equal("four\n", reader.Poll().Text);
            Equal("", reader.Poll().Text);
        });
        Test("Initial unterminated line and blank lines", () =>
        {
            Equal("b\nc", new TailReader(File("unterminated", "a\nb\nc"), 2).Poll().Text);
            Equal("\nb\n", new TailReader(File("blank", "a\n\nb\n"), 2).Poll().Text);
        });
        Test("TXT, JSON, XML, C#, Python and extensionless files", () =>
        {
            foreach (string extension in new[] { ".txt", ".json", ".xml", ".cs", ".py", "" })
            {
                string content = extension switch { ".json" => "{\"state\":\"ok\"}", ".xml" => "<state>ok</state>", ".cs" => "var state = \"ok\";", ".py" => "state = 'ok'", _ => "hello" };
                Equal(content, new TailReader(File("format" + extension, content), 500).Poll().Text);
            }
        });
        Test("Empty file starts following", () =>
        {
            string p = File("empty", "");
            var reader = new TailReader(p, 500);
            Equal("", reader.Poll().Text);
            System.IO.File.AppendAllText(p, "hello\n", Utf8);
            Equal("hello\n", reader.Poll().Text);
        });
        Test("Initially empty file detects Unicode when first written", () =>
        {
            string p = File("empty-unicode", "");
            var reader = new TailReader(p, 500); reader.Poll();
            System.IO.File.WriteAllText(p, "αβ\n", Encoding.Unicode);
            var result = reader.Poll();
            Equal("αβ\n", result.Text); Equal("utf-16", result.EncodingName);
        });

        Test("Split UTF-8 emoji across polls", () =>
        {
            string p = File("utf8", "hello ");
            var reader = new TailReader(p, 500);
            Equal("hello ", reader.Poll().Text);
            byte[] bytes = Utf8.GetBytes("😀\n");
            Append(p, bytes[..2]);
            Equal("", reader.Poll().Text);
            Append(p, bytes[2..]);
            Equal("😀\n", reader.Poll().Text);
        });
        Test("UTF-8 BOM is not displayed", () =>
        {
            string p = Path.Combine(root, "bom");
            System.IO.File.WriteAllText(p, "é\n", new UTF8Encoding(true));
            Equal("é\n", new TailReader(p, 500).Poll().Text);
        });
        Test("UTF-16 LE and BE including split code units", () =>
        {
            foreach (var encoding in new[] { Encoding.Unicode, Encoding.BigEndianUnicode })
            {
                string p = Path.Combine(root, encoding.WebName);
                System.IO.File.WriteAllText(p, "α\n", encoding);
                var reader = new TailReader(p, 500);
                Equal("α\n", reader.Poll().Text);
                byte[] bytes = encoding.GetBytes("β\n");
                Append(p, bytes[..1]);
                Equal("", reader.Poll().Text);
                Append(p, bytes[1..]);
                Equal("β\n", reader.Poll().Text);
            }
        });
        Test("UTF-32 BOM in both byte orders", () =>
        {
            foreach (bool big in new[] { false, true })
            {
                string p = Path.Combine(root, "utf32-" + big);
                System.IO.File.WriteAllText(p, "😀\n", new UTF32Encoding(big, true));
                Equal("😀\n", new TailReader(p, 500).Poll().Text);
            }
        });
        Test("Truncation clears old text and follows again", () =>
        {
            string p = File("truncate", "old old old\n");
            var reader = new TailReader(p, 500);
            reader.Poll();
            System.IO.File.WriteAllText(p, "", Utf8);
            var cleared = reader.Poll();
            True(cleared.Reset); Equal("", cleared.Text);
            System.IO.File.AppendAllText(p, "new\n", Utf8);
            Equal("new\n", reader.Poll().Text);
        });
        Test("Truncate and regrow larger between polls", () =>
        {
            string p = File("regrow", "old\n");
            var reader = new TailReader(p, 500); reader.Poll();
            System.IO.File.WriteAllText(p, "new content much longer\n", Utf8);
            var result = reader.Poll(); True(result.Reset); Equal("new content much longer\n", result.Text);
        });
        Test("Same-size rewrite resets the display", () =>
        {
            string p = File("same-size", "abc\n");
            var reader = new TailReader(p, 500); reader.Poll();
            System.IO.File.WriteAllText(p, "xyz\n", Utf8);
            var result = reader.Poll(); True(result.Reset); Equal("xyz\n", result.Text);
        });
        Test("Rename rotation with identical length and tail", () =>
        {
            string p = File("rotation", "same\n");
            var reader = new TailReader(p, 500); reader.Poll();
            System.IO.File.Move(p, p + ".old");
            System.IO.File.WriteAllText(p, "same\n", Utf8);
            var result = reader.Poll(); True(result.Reset); Equal("same\n", result.Text);
        });
        Test("Missing file recovers when recreated", () =>
        {
            string p = File("missing", "before\n");
            var reader = new TailReader(p, 500); reader.Poll();
            System.IO.File.Delete(p);
            Throws<IOException>(() => reader.Poll());
            System.IO.File.WriteAllText(p, "after\n", Utf8);
            var result = reader.Poll(); True(result.Reset); Equal("after\n", result.Text);
        });
        Test("Exclusive lock does not advance cursor", () =>
        {
            string p = File("locked", "before\n");
            var reader = new TailReader(p, 500); reader.Poll();
            using (var locked = new FileStream(p, FileMode.Append, FileAccess.Write, FileShare.None))
            {
                locked.Write(Utf8.GetBytes("after\n"));
                locked.Flush();
                Throws<IOException>(() => reader.Poll());
            }
            Equal("after\n", reader.Poll().Text);
        });
        Test("Large initial file reads bounded tail", () =>
        {
            string p = File("large", new string('x', TailReader.InitialBytes + 100) + "\nsecond-last\nlast\n");
            var result = new TailReader(p, 2).Poll();
            True(result.Windowed); Equal("second-last\nlast\n", result.Text);
        });
        Test("Large appended burst has no dropped or duplicated bytes", () =>
        {
            string p = File("burst", "start\n");
            var reader = new TailReader(p, 500); reader.Poll();
            string expected = string.Concat(Enumerable.Repeat("αβγ row\n", 70000));
            System.IO.File.AppendAllText(p, expected, Utf8);
            var actual = new StringBuilder();
            TailRead result;
            do { result = reader.Poll(); actual.Append(result.Text); } while (result.Position < result.Length);
            Equal(expected, actual.ToString());
        });
        Test("Display has character and line bounds", () =>
        {
            string giant = TextWindow.Bound(new string('x', TextWindow.MaxCharacters + 100));
            Equal(TextWindow.MaxCharacters, giant.Length);
            string lines = TextWindow.Bound(string.Concat(Enumerable.Range(0, 25000).Select(i => i + "\n")));
            Equal("5000", lines.Split('\n')[0]);
            True(lines.EndsWith("24999\n"));
        });
        Test("Per-word colors ignore case and retain literal metacharacters", () =>
        {
            var rules = new[] { new HighlightRule("error", "#B42318"), new HighlightRule("warn", "#A54100"), new HighlightRule("a.b", "#175CD3") };
            var spans = WordHighlighter.Find("ERROR warn Error a.b axb", rules);
            Equal(4, spans.Count);
            Equal("#B42318", spans[0].Color); Equal("#A54100", spans[1].Color);
            Equal(17, spans[3].Start);
        });
        Test("Overlapping rules prefer longest match at the same position", () =>
        {
            var spans = WordHighlighter.Find("ERROR error", [new("err", "#B42318"), new("error", "#175CD3")]);
            Equal(2, spans.Count); Equal(5, spans[0].Length); Equal("#175CD3", spans[0].Color);
        });
        Test("No matching or empty rules leaves text uncolored", () =>
        {
            Equal(0, WordHighlighter.Find("ordinary", []).Count);
            Equal(0, WordHighlighter.Find("ordinary", [new("", "#B42318"), new("error", "#B42318")]).Count);
        });
        Test("Headless WPF: open, pause, resume, search and rules", () =>
        {
            string p = File("window.log", "INFO ready\nERROR one\nwarning two\nERROR three\n");
            var window = new MainWindow(Path.Combine(root, "window-settings.json"));
            try
            {
                window.Measure(new Size(1180, 760)); window.Arrange(new Rect(0, 0, 1180, 760)); window.UpdateLayout();
                var headerIcon = (Image)window.FindName("AppHeaderIcon");
                True(headerIcon.Source is System.Windows.Media.Imaging.BitmapSource { PixelWidth: > 0 });
                Equal(window.Icon.ToString(), headerIcon.Source.ToString());
                Pump(window.OpenFileAsync(p));
                Equal(System.IO.File.ReadAllText(p), window.BufferText);
                var pause = (Button)window.FindName("PauseButton");
                pause.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PumpUntil(() => pause.Content?.ToString() == "Resume");
                string before = window.BufferText;
                System.IO.File.AppendAllText(p, "ERROR four\n", Utf8);
                Pump(window.RefreshAsync());
                Equal(before, window.BufferText);
                pause.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PumpUntil(() => window.BufferText.EndsWith("ERROR four\n") && !window.IsBusy);
                Equal(System.IO.File.ReadAllText(p), window.BufferText);
                var search = (TextBox)window.FindName("SearchBox");
                var viewer = (ListBox)window.FindName("Viewer");
                search.Text = "error";
                window.Find(false); Equal(1, viewer.SelectedIndex);
                window.Find(false); Equal(3, viewer.SelectedIndex);
                window.Find(true); Equal(1, viewer.SelectedIndex);
                window.ApplyRules([new("ERROR", "#B42318"), new("warning", "#A54100")]);
                var line = (DisplayLine)viewer.Items[1];
                var renderer = new HighlightedLine { Line = line };
                var runs = renderer.Inlines.OfType<Run>().ToArray();
                Equal("ERROR", runs[0].Text);
                Equal("#FFB42318", runs[0].Foreground.ToString());
                var warning = new HighlightedLine { Line = (DisplayLine)viewer.Items[2] };
                Equal("#FFA54100", warning.Inlines.OfType<Run>().First().Foreground.ToString());
                Equal(2, ((DisplayLine)viewer.Items[4]).Rules.Count);
                System.IO.File.AppendAllText(p, "error live arrival\n", Utf8);
                PumpUntil(() => window.BufferText.EndsWith("error live arrival\n") && !window.IsBusy);
                var liveRenderer = new HighlightedLine { Line = (DisplayLine)viewer.Items[viewer.Items.Count - 1] };
                Equal("error", liveRenderer.Inlines.OfType<Run>().First().Text);
                Equal("#FFB42318", liveRenderer.Inlines.OfType<Run>().First().Foreground.ToString());

                var missing = Path.Combine(root, "not-yet-created.log");
                Pump(window.OpenFileAsync(missing));
                Equal("Waiting", ((TextBlock)window.FindName("StateLabel")).Text);
                System.IO.File.WriteAllText(missing, "later\n", Utf8);
                PumpUntil(() => window.BufferText == "later\n" && !window.IsBusy);
                Equal("later\n", window.BufferText);
            }
            finally { window.Close(); }
        });
        Test("Headless WPF: highlight dialog builds and edits separate rules", () =>
        {
            var dialog = new HighlightWindow([new("error", "#B42318"), new("warning", "#A54100")]);
            try
            {
                dialog.Measure(new Size(560, 460)); dialog.Arrange(new Rect(0, 0, 560, 460)); dialog.UpdateLayout();
                var grid = (DataGrid)dialog.FindName("RulesGrid");
                Equal(2, grid.Items.Count);
                ((Button)dialog.FindName("AddButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Equal(3, grid.Items.Count);
                ((Button)dialog.FindName("RemoveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Equal(2, grid.Items.Count);
            }
            finally { dialog.Close(); }
        });
        ExtendedChecks();
        Console.WriteLine($"RESULT: {passed} passed; {failed} failed. Headless: no windows shown.");
        Console.WriteLine($"Fixture directory: {root}");
        return failed == 0 ? 0 : 1;
    }

    private static void Test(string name, Action action)
    {
        var clock = Stopwatch.StartNew();
        try { action(); passed++; Console.WriteLine($"PASS {name} ({clock.ElapsedMilliseconds} ms)"); }
        catch (Exception ex) { failed++; Console.WriteLine($"FAIL {name}: {ex}"); }
    }
    private static string File(string name, string content)
    { string path = Path.Combine(root, name); System.IO.File.WriteAllText(path, content, Utf8); return path; }
    private static void Append(string path, byte[] bytes)
    { using var file = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite); file.Write(bytes); }
    private static void Equal<T>(T expected, T actual)
    { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"Expected [{Abbrev(expected)}], actual [{Abbrev(actual)}]"); }
    private static string Abbrev<T>(T value) { string s = value?.ToString() ?? "null"; return s.Length > 200 ? s[..200] + "…" : s; }
    private static void True(bool value) { if (!value) throw new Exception("Expected true"); }
    private static void Throws<T>(Action action) where T : Exception
    { try { action(); } catch (T) { return; } throw new Exception($"Expected {typeof(T).Name}"); }
    private static void Pump(Task task)
    {
        PumpUntil(() => task.IsCompleted);
        task.GetAwaiter().GetResult();
    }
    private static void PumpUntil(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(10)) throw new TimeoutException("Headless dispatcher check exceeded 10 seconds.");
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(5);
        }
    }
}
