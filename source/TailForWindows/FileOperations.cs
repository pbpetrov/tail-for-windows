using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace TailForWindows;

internal sealed class LineFilter
{
    private readonly string query;
    private readonly Regex? regex;
    private readonly bool exclude;
    internal LineFilter(string query, bool useRegex, bool exclude = false)
    {
        this.query = query;
        this.exclude = exclude;
        // NonBacktracking makes runtime proportional to line length; unsupported constructs get a visible error.
        if (useRegex && query.Length > 0)
            regex = new Regex(query, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(100));
    }
    internal bool Matches(string line)
    {
        if (query.Length == 0) return true;
        bool matched = regex?.IsMatch(line) ?? line.Contains(query, StringComparison.OrdinalIgnoreCase);
        return exclude ? !matched : matched;
    }
    internal int IndexOf(string line) => regex?.Match(line) is { Success: true } match ? match.Index :
        regex is not null ? -1 : line.IndexOf(query, StringComparison.OrdinalIgnoreCase);
}

internal static class FileOperations
{
    internal static void CheckDestination(IEnumerable<string> inputs, string output)
    {
        string destination = Path.GetFullPath(output);
        string? destinationId = null;
        if (File.Exists(destination))
        {
            using var file = new FileStream(destination, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            destinationId = TailReader.FileIdentity(file.SafeFileHandle);
        }
        foreach (var input in inputs)
        {
            if (string.Equals(Path.GetFullPath(input), destination, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Choose an output file different from every input or monitored file.");
            if (destinationId is not null && File.Exists(input))
            {
                using var file = new FileStream(input, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (TailReader.FileIdentity(file.SafeFileHandle) == destinationId)
                    throw new IOException("The output refers to an input file through a link. Choose another output.");
            }
        }
    }

    internal static Task ExportAsync(IEnumerable<string> lines, string output, IEnumerable<string> protectedPaths, CancellationToken token) =>
        WriteAtomicAsync(output, protectedPaths, async stream =>
        {
            using var writer = new StreamWriter(stream, new UTF8Encoding(false), 65536, leaveOpen: true);
            foreach (var line in lines)
            {
                token.ThrowIfCancellationRequested();
                await writer.WriteLineAsync(line.AsMemory(), token);
            }
            await writer.FlushAsync(token);
        }, token);

    // Concatenate exact source bytes in the selected order, bounded by each file's length at open.
    internal static Task MergeAsync(IReadOnlyList<string> inputs, string output, CancellationToken token) =>
        WriteAtomicAsync(output, inputs, async destination =>
        {
            byte[] buffer = new byte[128 * 1024];
            foreach (string path in inputs)
            {
                token.ThrowIfCancellationRequested();
                using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, buffer.Length, true);
                long remaining = source.Length;
                while (remaining > 0)
                {
                    int read = await source.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), token);
                    if (read == 0) throw new IOException("An input was truncated during merging. No output was published.");
                    await destination.WriteAsync(buffer.AsMemory(0, read), token);
                    remaining -= read;
                }
            }
        }, token);

    private static async Task WriteAtomicAsync(string output, IEnumerable<string> inputs, Func<Stream, Task> write, CancellationToken token)
    {
        CheckDestination(inputs, output);
        string target = Path.GetFullPath(output);
        string temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
                await write(stream);
            CheckDestination(inputs, output);
            token.ThrowIfCancellationRequested();
            File.Move(temp, target, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
