using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace ChargeMaster;

/// <summary>Linux hidraw transport for compatible single-channel ChargeMaster devices. Serialize access per USB port.</summary>
public sealed class LinuxHid : IReportTransport, IDisposable
{
    private readonly SafeFileHandle handle;
    private static readonly int NoFollow = RuntimeInformation.ProcessArchitecture is Architecture.Arm64 or Architecture.Arm ? 0x8000 : 0x20000;
    private const int NonBlock = 0x800, CloseOnExec = 0x80000;
    private const string Descriptor = "05010900a101150026ff0019012908954075088102190129089102090095407508b100c0";

    private static bool Matches(string usb) =>
        File.ReadAllText(usb + "/idVendor").Trim() == "0000" &&
        File.ReadAllText(usb + "/idProduct").Trim() == "0001" &&
        File.ReadAllText(usb + "/product").Trim() == "C8051F3xx Development Board" &&
        File.ReadAllText(usb + "/manufacturer").Trim() == "SILICON LABORATORIES";

    /// <summary>List candidate ports from sysfs only. No HID reports are sent.</summary>
    public static IEnumerable<string> Discover()
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("Linux sysfs required.");
        foreach (var path in Directory.EnumerateDirectories("/sys/bus/usb/devices").Order(StringComparer.Ordinal))
        {
            var port = Path.GetFileName(path);
            if (!ValidPort(port)) continue;
            try
            {
                if (!Matches(path)) continue;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            yield return port;
        }
    }

    private static bool ValidPort(string bus) =>
        Regex.IsMatch(bus, @"\A[0-9]{1,3}-[0-9]{1,3}(\.[0-9]{1,3}){0,6}\z");

    public LinuxHid(string bus, string? expectedDeviceNumber = null)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("Linux hidraw required.");
        if (!ValidPort(bus))
            throw new ArgumentException("Expected a USB port such as 1-2.3.", nameof(bus));
        var usb = "/sys/bus/usb/devices/" + bus;
        string Read(string path) => File.ReadAllText(path).Trim();
        var number = expectedDeviceNumber ?? Read(usb + "/devnum");
        string root = Resolve(usb) + "/";
        if (Read(usb + "/devnum") != number || !Matches(usb))
            throw new IOException("USB charger identity changed.");
        var node = Directory.EnumerateDirectories("/sys/class/hidraw", "hidraw*")
            .SingleOrDefault(d => Resolve(d).StartsWith(root, StringComparison.Ordinal))
            ?? throw new IOException("Charger HID interface unavailable.");
        // sysfs advertises a full page even for a short HID descriptor. Read to EOF.
        using var descriptor = File.OpenRead(node + "/device/report_descriptor");
        Span<byte> actual = stackalloc byte[Descriptor.Length / 2 + 1];
        int size = descriptor.ReadAtLeast(actual, actual.Length, throwOnEndOfStream: false);
        if (!actual[..size].SequenceEqual(Convert.FromHexString(Descriptor)))
            throw new IOException("Unexpected charger interface.");
        int fd = open("/dev/" + Path.GetFileName(node), 2 | NoFollow | NonBlock | CloseOnExec);
        if (fd < 0) throw new IOException("Cannot open charger. Check hidraw permissions.");
        handle = new SafeFileHandle((IntPtr)fd, true);
        try
        {
            // AT_EMPTY_PATH binds the major/minor check to the open file descriptor.
            if (statx(handle, "", 0x1000, 0x7ff, out var st) != 0 || (st.Mode & 0xf000) != 0x2000 ||
                Read(node + "/dev") != $"{st.Major}:{st.Minor}" ||
                !Resolve(node).StartsWith(root, StringComparison.Ordinal) || Read(usb + "/devnum") != number)
                throw new IOException("USB device changed during open.");
        }
        catch { handle.Dispose(); throw; }
    }

    private static string Resolve(string path) =>
        new DirectoryInfo(path).ResolveLinkTarget(true)?.FullName ?? throw new IOException("USB path unavailable.");

    byte[] IReportTransport.Exchange(byte[] report)
    {
        if (report.Length != 65 || write(handle, report, 65) != 65) throw new IOException("Charger HID write failed.");
        var item = new PollFd { Fd = handle.DangerousGetHandle().ToInt32(), Events = 1 };
        if (poll(ref item, 1, 1000) != 1 || item.Returned != 1) throw new IOException("No response from charger.");
        byte[] response = new byte[64];
        int n = (int)read(handle, response, 64);
        if (n <= 0) throw new IOException("Charger HID read failed.");
        return response[..n];
    }

    public void Dispose() => handle.Dispose();

    [StructLayout(LayoutKind.Sequential)]
    private struct PollFd { public int Fd; public short Events, Returned; }

    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct Statx
    {
        [FieldOffset(28)] public ushort Mode;
        [FieldOffset(128)] public uint Major;
        [FieldOffset(132)] public uint Minor;
    }

    [DllImport("libc")] private static extern int open(string path, int flags);
    [DllImport("libc")] private static extern int statx(SafeFileHandle fd, string path, int flags, uint mask, out Statx stat);
    [DllImport("libc")] private static extern nint write(SafeFileHandle fd, byte[] bytes, nuint count);
    [DllImport("libc")] private static extern nint read(SafeFileHandle fd, [Out] byte[] bytes, nuint count);
    [DllImport("libc")] private static extern int poll(ref PollFd fd, nuint count, int timeout);
}
