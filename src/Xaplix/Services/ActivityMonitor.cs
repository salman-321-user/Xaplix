using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Xaplix.Services;

/// <summary>Measures disk and network speed between two calls of <see cref="Sample"/>.</summary>
public sealed class ActivityMonitor
{
    private const uint IOCTL_DISK_PERFORMANCE = 0x00070020;
    private const uint FILE_SHARE_READ_WRITE = 0x3;
    private const uint OPEN_EXISTING = 3;

    // DISK_PERFORMANCE is 88 bytes; only its first two fields are used: total bytes read and written since the PC started.
    private const int DiskPerformanceSize = 88;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, IntPtr inBuffer, int inSize,
        byte[] outBuffer, int outSize, out int returned, IntPtr overlapped);

    private readonly List<SafeFileHandle> _disks = new();
    private long _lastRead, _lastWritten, _lastReceived, _lastSent;
    private DateTime _lastTime;
    private bool _primed;

    public ActivityMonitor()
    {
        // Physical disks can be opened for these statistics without administrator rights (no read access is asked for).
        for (int i = 0; i < 16; i++)
        {
            var handle = CreateFileW($@"\\.\PhysicalDrive{i}", 0, FILE_SHARE_READ_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                handle.Dispose();
                continue;
            }

            _disks.Add(handle);
        }
    }

    /// <summary>Bytes per second read from / written to disk, and received / sent over the network, since the last call.</summary>
    public (double DiskRead, double DiskWrite, double NetDown, double NetUp) Sample()
    {
        long read = 0, written = 0;
        var buffer = new byte[DiskPerformanceSize];
        foreach (var disk in _disks)
        {
            if (DeviceIoControl(disk, IOCTL_DISK_PERFORMANCE, IntPtr.Zero, 0, buffer, buffer.Length, out _, IntPtr.Zero))
            {
                read += BitConverter.ToInt64(buffer, 0);
                written += BitConverter.ToInt64(buffer, 8);
            }
        }

        long received = 0, sent = 0;
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                var stats = nic.GetIPStatistics();
                received += stats.BytesReceived;
                sent += stats.BytesSent;
            }
        }
        catch
        {
            // Network adapters changed while reading: report zero this time.
        }

        var now = DateTime.UtcNow;
        double seconds = (now - _lastTime).TotalSeconds;
        var result = (0.0, 0.0, 0.0, 0.0);
        if (_primed && seconds > 0.1)
        {
            result = (Rate(read, _lastRead, seconds), Rate(written, _lastWritten, seconds),
                      Rate(received, _lastReceived, seconds), Rate(sent, _lastSent, seconds));
        }

        (_lastRead, _lastWritten, _lastReceived, _lastSent, _lastTime, _primed) = (read, written, received, sent, now, true);
        return result;
    }

    private static double Rate(long now, long before, double seconds) => now >= before ? (now - before) / seconds : 0;
}
