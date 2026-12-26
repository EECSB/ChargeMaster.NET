namespace ChargeMaster;

// Channel-aware report formats from skyrc-usb. See THIRD-PARTY-NOTICES.txt.
// An output index (0..3), a framed channel mask and a balance cell are different things.
public sealed partial class Charger
{
    private static byte[] DecodeReport(byte[] report, byte command, int output, bool identity = false)
    {
        ReadOnlySpan<byte> b = report;
        if (b.Length > 0 && b[0] == 0) b = b[1..];
        if (b.Length < 3 || b.Length > 64) throw new IOException("Invalid report size.");
        if (b[0] == command)
        {
            if (b[1] != output && !(identity && b[1] == 0))
                throw new IOException("Unexpected direct report channel.");
            return b[2..].ToArray();
        }
        int end = b[1] + 2;
        if (b[0] != 15 || b[1] < 3 || b.Length < end + 2 || b[2] != command ||
            (b[3] != (1 << output) && !(identity && b[3] == 0)) ||
            b[end] != 255 || b[end + 1] != 255 || Sum(b[2..(end - 1)]) != b[end - 1])
            throw new IOException("Invalid charger command, channel, length or checksum.");
        return b[4..(end - 1)].ToArray();
    }

    private byte[] Receive(DeviceInfo device, byte code, int minimum)
    {
        var b = DecodeReport(transport.Exchange(Frame(code, device.Mask)), code, channel);
        if (b.Length < minimum) throw new IOException("Incomplete channel report.");
        return b;
    }

    private static int[] Cells(byte[] b, int offset, int count) =>
        Enumerable.Range(0, count).Select(i => Word(b, offset + 2 * i)).ToArray();

    private ProgramStatus AddressedStatus(DeviceInfo device)
    {
        var b = Receive(device, 0x5f, 6);
        if (b.Length < 28) return new(device, b[0], b[4] * 100, b[5] * 100);
        return new ProgramStatus(device, b[0], b[26] * 100, b[27] * 100) { CellsMv = Cells(b, 1, 6) };
    }

    private static readonly string[] ChannelErrors =
    [
        "Internal overtemperature", "External overtemperature", "Low DC input", "High DC input",
        "Timer expired", "Capacity reached", "Reverse polarity", "Control failure",
        "Hardware failure", "Input failed", "Lost connection", "Invalid cell voltage",
        "Balance connection fault", "Battery absent", "Wrong cell count", "Check main leads",
        "Fully charged", "No charge required", "High cell voltage", "Lost connection",
        "Lost connection", "Lost connection", "Battery error", "Cell imbalance",
        "Conflicting modes", "Output overload", "DC mode error", "Low AC/DC input",
        "DC power setting error", "No discharge current", "Discharger offline", "Other error"
    ];

    internal static string DescribeFault(DeviceInfo device, int code) =>
        device.Addressed && code is >= 128 and <= 159 ? ChannelErrors[code - 128] : ChargerFault.Describe(code);

    private Activity AddressedActivity(DeviceInfo device)
    {
        var b = Receive(device, 0x55, 9);
        int mode = b[0];
        if (mode >= 128) return new(device, "Fault", FaultCode: mode);
        var state = mode switch { 0 => "Idle", 1 or 2 => "Running", 3 or 4 => "Finished", _ => "Unknown" };
        int n = Math.Clamp((b.Length - 13) / 2, 0, device.BalanceChannels);
        return new Activity(device, state, CurrentMa: Word(b, 5), ElapsedSeconds: Math.Max(0, Word(b, 1) - 1),
            TransferredMah: Word(b, 7), OutputMv: Word(b, 3),
            ExternalTemperatureC: b.Length > 9 ? b[9] : null, InternalTemperatureC: b.Length > 10 ? b[10] : null,
            ResistanceMilliohms: b.Length >= 13 ? Word(b, 11) : null,
            RunningCellsMv: Cells(b, 13, n));
    }

    private Reading ReadAddressed(DeviceInfo device)
    {
        var system = Receive(device, 0x5a, 14);
        var status = AddressedStatus(device);
        var a = AddressedActivity(device);
        var values = status.CellsMv.Length > 0 ? status.CellsMv : a.RunningCellsMv ?? [];
        int[] cells = new int[device.BalanceChannels];
        values.AsSpan(0, Math.Min(values.Length, cells.Length)).CopyTo(cells);
        int pack = a.OutputMv ?? 0;
        // A missing main-lead reading must never be synthesized from a cell sum for Start.
        return new Reading(pack, cells, system[10], system[3] != 0, Word(system, 7),
            system[2] != 0, Word(system, 5), system[0] != 0, system[1] != 0,
            system[11] * 1000, system[9], a.State, a.CurrentMa, a.ElapsedSeconds, a.TransferredMah, a.FaultCode)
        {
            Device = device, ProgramStatus = status, OutputMv = a.OutputMv,
            RunningCellsMv = a.RunningCellsMv, ExternalTemperatureC = a.ExternalTemperatureC,
            InternalTemperatureC = a.InternalTemperatureC, ResistanceMilliohms = a.ResistanceMilliohms,
            NiMhPeakMv = system[12], NiCdPeakMv = system[13],
            AcPowerWatts = system.Length > 14 ? system[14] : null,
            TemperatureProtection = system.Length > 15 ? system[15] != 0 : null
        };
    }
}
