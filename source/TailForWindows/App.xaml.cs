using System.IO;
using System.Windows;
namespace TailForWindows;

internal sealed record LaunchOptions(List<string> Files, string? Encoding, int? Interval, string? Filter, bool Regex)
{
    internal static LaunchOptions Parse(string[] args)
    {
        List<string> files = [];
        string? encoding = null, filter = null; int? interval = null;
        bool regex = false, pathsOnly = false;
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (pathsOnly) { files.Add(arg); continue; }
            if (arg == "--") { pathsOnly = true; continue; }
            if (arg == "--regex") { regex = true; continue; }
            if (arg is "--encoding" or "--interval" or "--filter")
            {
                if (++i >= args.Length) throw new ArgumentException("Missing value for " + arg);
                if (arg == "--encoding") { encoding = args[i]; if (encoding != "Auto") encoding = FileEncodings.Get(encoding).WebName; }
                else if (arg == "--filter") filter = args[i];
                else { if (!int.TryParse(args[i], out int ms) || ms is < 100 or > 1_800_000) throw new ArgumentException("Interval must be 100–1800000 milliseconds."); interval = ms; }
            }
            else if (arg.StartsWith("--")) throw new ArgumentException("Unknown option: " + arg);
            else files.Add(arg);
        }
        if (filter is not null) _ = new LineFilter(filter, regex);
        return new(files, encoding, interval, filter, regex);
    }
}
public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            _ = LaunchOptions.Parse(e.Args);
            var window = new MainWindow();
            MainWindow = window;
            window.Show();
            await window.LoadStartupAsync(e.Args);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        { MessageBox.Show(ex.Message, "Tail for Windows", MessageBoxButton.OK, MessageBoxImage.Warning); Shutdown(1); }
    }
}
