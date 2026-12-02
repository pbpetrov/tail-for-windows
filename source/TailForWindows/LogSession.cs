using System.ComponentModel;
using System.IO;

namespace TailForWindows;

internal sealed class LogSession(string path, int lines, string encoding) : INotifyPropertyChanged
{
    internal string Path { get; } = System.IO.Path.GetFullPath(path);
    internal TailReader Reader = new(path, lines, encoding);
    internal string EncodingChoice = encoding;
    internal string Text = "", Status = "Opening", EncodingName = "", Filter = "", Search = "";
    internal bool Paused, Busy, Closed, Regex, Exclude;
    internal long Length, Position;
    internal TailRead? Page;
    internal int SearchRow = -1;
    internal List<long> PageHistory = [];
    internal int NavigationVersion;
    private bool unread;
    public string Header => (unread ? "● " : "") + System.IO.Path.GetFileName(Path);
    public string FullPath => Path;
    internal void MarkUnread(bool value) { unread = value; PropertyChanged?.Invoke(this, new(nameof(Header))); }
    public event PropertyChangedEventHandler? PropertyChanged;
}
