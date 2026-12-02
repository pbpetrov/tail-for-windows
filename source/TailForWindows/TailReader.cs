using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace TailForWindows;

internal sealed record TailRead(string Text, bool Reset, string Reason, long Position, long Length, string EncodingName, bool Windowed, long Start = 0);

internal static class WindowOffsets
{
    internal static long Start(long length, long? requested, int capacity, int unit, int bom)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        long start = requested.HasValue ? Math.Clamp(requested.Value, Math.Min(bom, length), length)
            : Math.Max(Math.Min(bom, length), length - capacity);
        return start - Math.Max(0, start - bom) % unit;
    }

    internal static long FromPercent(long length, decimal percent)
    {
        if (percent < 0 || percent > 100) throw new ArgumentOutOfRangeException(nameof(percent));
        return (long)(length * (percent / 100m));
    }
}

internal static class FileEncodings
{
    internal static readonly string[] Choices = ["Auto", "utf-8", "utf-16", "utf-16BE", "utf-32", "windows-1252", "ibm850", "us-ascii"];
    static FileEncodings() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    internal static Encoding Get(string name) => int.TryParse(name, out int code) ? Encoding.GetEncoding(code) : Encoding.GetEncoding(name);
    internal static (Encoding Encoding, int Bom, int Unit) Detect(ReadOnlySpan<byte> bytes, string choice)
    {
        Encoding detected = new UTF8Encoding(false);
        int bom = 0;
        if (bytes.StartsWith(new byte[] {255, 254, 0, 0})) { detected = new UTF32Encoding(false, false); bom = 4; }
        else if (bytes.StartsWith(new byte[] {0, 0, 254, 255})) { detected = new UTF32Encoding(true, false); bom = 4; }
        else if (bytes.StartsWith(new byte[] {239, 187, 191})) { detected = new UTF8Encoding(false); bom = 3; }
        else if (bytes.StartsWith(new byte[] {255, 254})) { detected = Encoding.Unicode; bom = 2; }
        else if (bytes.StartsWith(new byte[] {254, 255})) { detected = Encoding.BigEndianUnicode; bom = 2; }
        Encoding selected = choice == "Auto" ? detected : Get(choice);
        if (selected.CodePage != detected.CodePage) bom = 0;
        int unit = selected.CodePage is 12000 or 12001 ? 4 : selected.CodePage is 1200 or 1201 ? 2 : 1;
        return (selected, bom, unit);
    }

    // A page has no persistent decoder. Leave an incomplete trailing character for the next page.
    internal static int CompletePrefix(byte[] data, int count, Encoding encoding)
    {
        if (encoding.CodePage is 12000 or 12001) return count - count % 4;
        if (encoding.CodePage is 1200 or 1201)
        {
            count -= count % 2;
            if (count >= 2)
            {
                int last = encoding.CodePage == 1200 ? data[count - 2] | data[count - 1] << 8 : data[count - 2] << 8 | data[count - 1];
                if (last is >= 0xD800 and <= 0xDBFF) count -= 2;
            }
            return count;
        }
        if (encoding.CodePage == 65001 && count > 0)
        {
            int start = count - 1;
            while (start > 0 && (data[start] & 0xC0) == 0x80) start--;
            int expected = data[start] switch { >= 0xF0 and <= 0xF4 => 4, >= 0xE0 and <= 0xEF => 3, >= 0xC2 and <= 0xDF => 2, _ => 1 };
            if (count - start < expected) return start;
        }
        return count;
    }
}

/// <summary>Serial file cursor shared by live following and bounded whole-file navigation.</summary>
internal sealed class TailReader(string path, int initialLines, string encodingChoice = "Auto", long? initialOffset = null)
{
    internal const int InitialBytes = 4 * 1024 * 1024;
    internal const int BatchBytes = 4 * 1024 * 1024;
    internal const int PageBytes = 256 * 1024;
    private string? identity;
    private long position;
    private byte[] anchor = [];
    private Decoder? decoder;
    private Encoding encoding = new UTF8Encoding(false);
    internal string Path { get; } = System.IO.Path.GetFullPath(path);

    internal TailRead Poll()
    {
        using var file = new FileStream(Path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, 65536, FileOptions.RandomAccess);
        return Poll(file, FileIdentity(file.SafeFileHandle));
    }

    // The stream overload lets boundary checks exercise the actual reader at offsets beyond local storage limits.
    internal TailRead Poll(Stream file, string currentIdentity)
    {
        long length = file.Length;
        bool first = identity is null;
        bool reset = first || (position == 0 && length > 0) || identity != currentIdentity || length < position;
        string reason = first ? "Opened" : "File replaced or cleared";
        if (!reset && anchor.Length > 0)
        {
            file.Position = position - anchor.Length;
            byte[] probe = new byte[anchor.Length];
            reset = Read(file, probe) != probe.Length || !probe.AsSpan().SequenceEqual(anchor);
            if (reset) reason = "File rewritten";
        }

        Decoder nextDecoder;
        long start;
        bool windowed = false;
        int unit = 1;
        if (reset)
        {
            file.Position = 0;
            byte[] header = new byte[4];
            int headerCount = Read(file, header);
            var detected = FileEncodings.Detect(header.AsSpan(0, headerCount), encodingChoice);
            encoding = detected.Encoding;
            unit = detected.Unit;
            nextDecoder = encoding.GetDecoder();
            start = WindowOffsets.Start(length, initialOffset, InitialBytes, unit, detected.Bom);
            windowed = start > detected.Bom;
        }
        else { nextDecoder = decoder!; start = position; }

        file.Position = start;
        int capacity = initialOffset.HasValue ? PageBytes : reset ? InitialBytes : BatchBytes;
        int count = (int)Math.Min(Math.Max(0, length - start), capacity);
        byte[] bytes = new byte[count];
        int read = Read(file, bytes);
        if (initialOffset.HasValue && start + read < length) read = FileEncodings.CompletePrefix(bytes, read, encoding);
        long nextPosition = start + read;
        int anchorSize = (int)Math.Min(64, nextPosition);
        byte[] nextAnchor = new byte[anchorSize];
        file.Position = nextPosition - anchorSize;
        if (Read(file, nextAnchor) != anchorSize)
            throw new IOException("File changed during reading; waiting for a stable read.");

        int skip = 0;
        if (windowed && encoding.CodePage == 65001)
            while (skip < read && (bytes[skip] & 0xC0) == 0x80) skip++;
        char[] chars = new char[(read - skip) * 2 + 4];
        int decoded = nextDecoder.GetChars(bytes, skip, read - skip, chars, 0,
            flush: initialOffset.HasValue && nextPosition == length);
        string text = new(chars, 0, decoded);
        if (windowed && !initialOffset.HasValue)
        {
            int newline = text.IndexOf('\n');
            if (newline >= 0) text = text[(newline + 1)..];
        }
        if (reset && !initialOffset.HasValue) text = TextWindow.LastLines(text, initialLines);
        identity = currentIdentity;
        position = nextPosition;
        anchor = nextAnchor;
        decoder = nextDecoder;
        return new TailRead(text, reset, reason, position, length, encoding.WebName, windowed, start);
    }

    internal static TailRead ReadPage(string path, long offset, string encoding = "Auto") =>
        new TailReader(path, int.MaxValue, encoding, offset).Poll();

    private static int Read(Stream file, byte[] bytes)
    {
        int offset = 0;
        while (offset < bytes.Length)
        {
            int count = file.Read(bytes, offset, bytes.Length - offset);
            if (count == 0) break;
            offset += count;
        }
        return offset;
    }

    internal static string FileIdentity(SafeFileHandle handle)
    {
        // ReFS uses 128-bit file IDs. Retain the older API as a filesystem compatibility fallback.
        if (GetFileInformationByHandleEx(handle, 18, out var id, (uint)Marshal.SizeOf<FileIdInfo>()))
            return $"{id.Volume:X16}:{id.Low:X16}{id.High:X16}";
        if (!GetFileInformationByHandle(handle, out var info))
            throw new IOException("Cannot identify the file.", new Win32Exception(Marshal.GetLastWin32Error()));
        return $"{info.VolumeSerialNumber:X8}:{info.FileIndexHigh:X8}{info.FileIndexLow:X8}";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileIdInfo { public ulong Volume, Low, High; }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int informationClass, out FileIdInfo info, uint size);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInformation information);
    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint FileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime, LastAccessTime, LastWriteTime;
        public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
    }
}

internal static class TextWindow
{
    internal const int MaxCharacters = 2_000_000;
    internal const int MaxLines = 20_000;
    internal static string LastLines(string text, int lines)
    {
        int end = text.Length - 1;
        if (end >= 0 && text[end] == '\n') end--;
        int found = 0;
        for (int i = end; i >= 0; i--)
            if (text[i] == '\n' && ++found == lines) return text[(i + 1)..];
        return text;
    }
    internal static string Bound(string text)
    {
        if (text.Length > MaxCharacters)
        {
            int start = text.Length - MaxCharacters;
            if (char.IsLowSurrogate(text[start])) start++;
            int newline = text.IndexOf('\n', start);
            text = text[(newline >= 0 ? newline + 1 : start)..];
        }
        return LastLines(text, MaxLines);
    }
}
