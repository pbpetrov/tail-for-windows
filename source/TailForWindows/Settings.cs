using System.IO;
using System.Text.Json;

namespace TailForWindows;

internal sealed class AppSettings
{
    public List<HighlightRule> Rules { get; set; } = [];
    public List<string> OpenFiles { get; set; } = [];
    public List<string> RecentFiles { get; set; } = [];
    public int RefreshMilliseconds { get; set; } = 500;
    public string FontFamily { get; set; } = "Consolas";
    public double FontSize { get; set; } = 14;
    public bool Wrap { get; set; }
    public string Encoding { get; set; } = "Auto";
    public int InitialLines { get; set; } = 500;
    public bool AutoScroll { get; set; } = true;
}

internal sealed class SettingsStore(string path)
{
    internal static string DefaultPath(string applicationDirectory)
    {
        if (File.Exists(System.IO.Path.Combine(applicationDirectory, "installed.mode")))
            return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Tail for Windows", "settings.json");

        return System.IO.Path.Combine(applicationDirectory, "settings.json");
    }

    internal string Path { get; } = System.IO.Path.GetFullPath(path);
    internal AppSettings Load()
    {
        if (!File.Exists(Path)) return new();
        var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(Path)) ?? throw new InvalidDataException("Settings are empty.");
        if (settings.RefreshMilliseconds is < 100 or > 1_800_000 || !double.IsFinite(settings.FontSize) || settings.FontSize is < 8 or > 48)
            throw new InvalidDataException("Settings contain an invalid refresh interval or font size.");
        if (settings.Rules is null || settings.OpenFiles is null || settings.RecentFiles is null || string.IsNullOrWhiteSpace(settings.FontFamily))
            throw new InvalidDataException("Settings are missing required values.");
        if (settings.Rules.Count > 32 || settings.Rules.Any(r => r is null || string.IsNullOrWhiteSpace(r.Word) || r.Word.Length > 200 || !WordHighlighter.ValidColor(r.Color)))
            throw new InvalidDataException("Settings contain an invalid highlight rule.");
        if (settings.InitialLines is < 1 or > 20000 || settings.OpenFiles.Any(string.IsNullOrWhiteSpace) || settings.RecentFiles.Any(string.IsNullOrWhiteSpace) || string.IsNullOrWhiteSpace(settings.Encoding))
            throw new InvalidDataException("Settings contain an invalid line count, path or encoding.");
        if (settings.Encoding != "Auto") FileEncodings.Get(settings.Encoding);
        return settings;
    }
    internal void Save(AppSettings settings)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        string temp = Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, Path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
