using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using TailForWindows;

internal static partial class Program
{
    private static void LargeFileChecks()
    {
        Test("Actual reader at simulated 8 PiB, 35 PiB and signed 64-bit boundary", () =>
        {
            foreach (long length in new[] { 8L << 50, 35L << 50, long.MaxValue })
            {
                using var stream = new HugeStream(length);
                var reader = new TailReader("virtual.log", 2);
                var result = reader.Poll(stream, "virtual-id");
                Equal(length, result.Length); Equal(length, result.Position); Equal("LARGE-END\n", result.Text);
                Equal("", reader.Poll(stream, "virtual-id").Text);
                var page = new TailReader("virtual.log", 500, "Auto", length - 32).Poll(stream, "virtual-id");
                True(page.Text.EndsWith("LARGE-END\n")); Equal(length, page.Position);
                Equal(length, WindowOffsets.FromPercent(length, 100));
                Equal(length / 2, WindowOffsets.FromPercent(length, 50));
                Console.WriteLine($"SIMULATED logical bytes={length}; initial/page/unchanged-poll/percentage checks passed; not real storage.");
            }
        });
        Test("Sparse NTFS: 2 GiB, 4 GiB, 1 TiB and local file-size boundary", () =>
        {
            string driveRoot = Path.GetPathRoot(root)!;
            Equal("NTFS", new DriveInfo(driveRoot).DriveFormat);
            if (!GetDiskFreeSpace(driveRoot, out uint sectors, out uint bytesPerSector, out _, out _)) throw new Win32Exception(Marshal.GetLastWin32Error());
            long cluster = (long)sectors * bytesPerSector;
            long documentedLimit = ((1L << 32) - 1) * cluster;
            string path = Path.Combine(root, "sparse-boundary.log");
            try
            {
                using var sparse = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
                if (!DeviceIoControl(sparse.SafeFileHandle, 0x900C4, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "FSCTL_SET_SPARSE failed; no large length was set.");
                long accepted;
                int? rejectedError = null;
                try { sparse.SetLength(documentedLimit); accepted = documentedLimit; }
                catch (Exception ex) when (ex is IOException or ArgumentOutOfRangeException)
                {
                    rejectedError = ex.HResult;
                    long low = (1L << 32) * cluster - 65536;
                    sparse.SetLength(low);
                    long high = documentedLimit;
                    while (high - low > 1)
                    {
                        long mid = low + (high - low) / 2;
                        try { sparse.SetLength(mid); low = mid; }
                        catch (Exception probeError) when (probeError is IOException or ArgumentOutOfRangeException) { high = mid; }
                    }
                    accepted = low;
                    Console.WriteLine($"NTFS first rejected byte length={high}; initial rejection HRESULT=0x{ex.HResult:X8}");
                }
                Console.WriteLine($"NTFS cluster bytes={cluster}; documented cluster-count upper bound={documentedLimit}; largest successful probe={accepted}; ceiling rejection observed={rejectedError.HasValue}");
                foreach (long size in new[] { (1L << 31) + 17, (1L << 32) + 17, 1L << 40, accepted })
                {
                    sparse.SetLength(size - 64);
                    byte[] marker = Utf8.GetBytes("\nLARGE-END\n");
                    sparse.Position = sparse.Length - marker.Length; sparse.Write(marker); sparse.Flush(true);
                    var watch = Stopwatch.StartNew();
                    var reader = new TailReader(path, 2);
                    var result = reader.Poll(); Equal(size - 64, result.Position); Equal("LARGE-END\n", result.Text);
                    long initialMs = watch.ElapsedMilliseconds;
                    sparse.Position = sparse.Length; sparse.Write(Utf8.GetBytes("APPEND\n")); sparse.Flush(true);
                    Equal("APPEND\n", reader.Poll().Text);
                    sparse.SetLength(size); sparse.Position = size - marker.Length; sparse.Write(marker); sparse.Flush(true);
                    var page = TailReader.ReadPage(path, size - 32);
                    True(page.Text.EndsWith("LARGE-END\n")); Equal(size, page.Position);
                    Equal("LARGE-END\n", new TailReader(path, 1).Poll().Text);
                    uint lowBytes = GetCompressedFileSize(path, out uint highBytes);
                    if (lowBytes == uint.MaxValue && Marshal.GetLastWin32Error() != 0) throw new Win32Exception(Marshal.GetLastWin32Error());
                    ulong allocated = ((ulong)highBytes << 32) | lowBytes;
                    True(allocated < 16 * 1024 * 1024);
                    Console.WriteLine($"REAL NTFS sparse logical bytes={size}; allocated bytes={allocated}; initial tail elapsed ms={initialMs}; tail, append and page passed.");
                }
            }
            finally { if (System.IO.File.Exists(path)) System.IO.File.Delete(path); }
            True(!System.IO.File.Exists(path));
            Console.WriteLine("Sparse fixture removed. ReFS real-storage maximum was not tested. Timings are single local observations, not throughput guarantees.");
        });
    }

    private sealed class HugeStream(long length) : Stream
    {
        private readonly byte[] marker = Utf8.GetBytes("\nLARGE-END\n");
        private long position;
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position {get => position; set {if (value < 0 || value > length) throw new ArgumentOutOfRangeException(nameof(value)); position = value;}}
        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = (int)Math.Min(count, length - position);
            Array.Clear(buffer, offset, read);
            long markerStart = length - marker.Length;
            long intersection = Math.Max(position, markerStart);
            long end = position + read;
            if (intersection < end) Array.Copy(marker, (int)(intersection - markerStart), buffer, offset + (int)(intersection - position), (int)(end - intersection));
            position = end; return read;
        }
        public override long Seek(long offset, SeekOrigin origin) {Position = origin switch {SeekOrigin.Begin => offset, SeekOrigin.Current => checked(position + offset), _ => checked(length + offset)}; return position;}
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetDiskFreeSpace(string root, out uint sectorsPerCluster, out uint bytesPerSector, out uint freeClusters, out uint totalClusters);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint control, IntPtr input, uint inputSize, IntPtr output, uint outputSize, out uint returned, IntPtr overlapped);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetCompressedFileSize(string path, out uint high);
}
