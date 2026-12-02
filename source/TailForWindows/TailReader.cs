using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace TailForWindows;

internal sealed record TailRead(string Text, bool Reset, string Reason, long Position, long Length, string EncodingName, bool Windowed);

/// <summary>One cursor per followed path. Call serially; file handles live only for one poll.</summary>
internal sealed class TailReader(string path, int initialLines)
{
    internal const int InitialBytes = 4 * 1024 * 1024;
    internal const int BatchBytes = 256 * 1024;
    private string? identity;
    private long position;
    private byte[] anchor = [];
    private Decoder? decoder;
    private string encodingName = "UTF-8";
    internal string Path { get; } = System.IO.Path.GetFullPath(path);

    internal TailRead Poll()
    {
        using var file = new FileStream(Path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, 65536, FileOptions.RandomAccess);
        var currentIdentity = FileIdentity(file.SafeFileHandle);
        long length = file.Length;
        bool first = identity is null;
        bool reset = first || (position == 0 && length > 0) || identity != currentIdentity || length < position;
        string reason = first ? "Opened" : "File replaced or cleared";

        // Compare the bytes at the old cursor to detect a truncate-and-regrow between polls.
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
            var (encoding, bom, alignment) = Detect(header.AsSpan(0, headerCount));
            encodingName = encoding.WebName;
            unit = alignment;
            nextDecoder = encoding.GetDecoder();
            start = Math.Max(bom, length - InitialBytes);
            if (start > bom)
            {
                start += (unit - ((start - bom) % unit)) % unit;
                windowed = true;
            }
        }
        else
        {
            nextDecoder = decoder!;
            start = position;
        }

        file.Position = start;
        int count = (int)Math.Min(Math.Max(0, length - start), reset ? InitialBytes : BatchBytes);
        byte[] bytes = new byte[count];
        int read = Read(file, bytes);
        long nextPosition = start + read;
        // Read the new anchor before advancing decoder state; I/O failures leave the old cursor intact.
        int anchorSize = (int)Math.Min(64, nextPosition);
        byte[] nextAnchor = new byte[anchorSize];
        file.Position = nextPosition - anchorSize;
        if (Read(file, nextAnchor) != anchorSize)
            throw new IOException("File changed during reading; waiting for a stable read.");

        int skip = 0;
        if (windowed && unit == 1)
            while (skip < read && (bytes[skip] & 0xC0) == 0x80) skip++;
        char[] chars = new char[(read - skip) * 2 + 4];
        int decoded = nextDecoder.GetChars(bytes, skip, read - skip, chars, 0, flush: false);
        string text = new(chars, 0, decoded);
        if (windowed)
        {
            int newline = text.IndexOf('\n');
            if (newline >= 0) text = text[(newline + 1)..];
        }
        if (reset) text = TextWindow.LastLines(text, initialLines);

        identity = currentIdentity;
        position = nextPosition;
        anchor = nextAnchor;
        decoder = nextDecoder;
        return new TailRead(text, reset, reason, position, length, encodingName, windowed);
    }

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

    private static (Encoding, int, int) Detect(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith(new byte[] { 0xFF, 0xFE, 0, 0 })) return (new UTF32Encoding(false, false), 4, 4);
        if (bytes.StartsWith(new byte[] { 0, 0, 0xFE, 0xFF })) return (new UTF32Encoding(true, false), 4, 4);
        if (bytes.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) return (new UTF8Encoding(false), 3, 1);
        if (bytes.StartsWith(new byte[] { 0xFF, 0xFE })) return (Encoding.Unicode, 2, 2);
        if (bytes.StartsWith(new byte[] { 0xFE, 0xFF })) return (Encoding.BigEndianUnicode, 2, 2);
        return (new UTF8Encoding(false), 0, 1);
    }

    private static string FileIdentity(SafeFileHandle handle)
    {
        if (!GetFileInformationByHandle(handle, out var info))
            throw new IOException("Cannot identify the file.", new Win32Exception(Marshal.GetLastWin32Error()));
        return $"{info.VolumeSerialNumber:X8}:{info.FileIndexHigh:X8}{info.FileIndexLow:X8}";
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInformation information);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint FileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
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
