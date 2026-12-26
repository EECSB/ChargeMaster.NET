using System.Buffers.Binary;

namespace ChargeMaster;

public interface IReportTransport
{
    // One 65-byte HID write (including report ID), then one response without the ID.
    byte[] Exchange(byte[] report);
}

/// <summary>Single-channel 5F report. Informational values can differ from nameplate limits.</summary>
public sealed record ProgramStatus(DeviceInfo Device, int RawMode, int ReportedChargeMa, int ReportedDischargeMa)
{
    public int[] CellsMv { get; init; } = [];
}

public sealed record Activity(DeviceInfo Device, string State, int? CurrentMa = null,
    int? ElapsedSeconds = null, int? TransferredMah = null, int? FaultCode = null,
    int? OutputMv = null, int? ExternalTemperatureC = null, int? InternalTemperatureC = null,
    int? ResistanceMilliohms = null, int[]? RunningCellsMv = null)
{
    public decimal? OutputWatts => (decimal?)OutputMv * CurrentMa / 1_000_000m;
    public string? FaultMessage => FaultCode is int code ? Charger.DescribeFault(Device, code) : null;
}

public sealed record Reading(int PackMv, int[] CellsMv, int RestMinutes, bool TimerEnabled,
    int TimerLimit, bool CapacityEnabled, int CapacityLimit, bool KeyBeep, bool Buzzer,
    int InputCutoffMv, int TemperatureLimit, string State, int? CurrentMa = null,
    int? ElapsedSeconds = null, int? TransferredMah = null, int? FaultCode = null,
    bool Acknowledged = false)
{
    public required DeviceInfo Device { get; init; }
    public int? AcPowerWatts { get; init; }
    public int? NiMhPeakMv { get; init; }
    public int? NiCdPeakMv { get; init; }
    public bool? TemperatureProtection { get; init; }
    public ProgramStatus? ProgramStatus { get; init; }
    public string Model => Device.Model;
    public decimal? OutputWatts => (decimal?)OutputMv * CurrentMa / 1_000_000m;
    public string? FaultMessage => FaultCode is int code ? Charger.DescribeFault(Device, code) : null;
    public int? OutputMv { get; init; }
    public int? ExternalTemperatureC { get; init; }
    public int? InternalTemperatureC { get; init; }
    public int? ResistanceMilliohms { get; init; }
    public int[]? RunningCellsMv { get; init; }
    public int? TimerMinutes => TimerEnabled ? TimerLimit : null;
    public int? CapacityMah => CapacityEnabled ? CapacityLimit : null;
}

public sealed class Review
{
    public Reading Reading { get; }
    public ProgramProfile Profile { get; }
    internal readonly int[] Voltages;
    private readonly long created = Environment.TickCount64;
    private int used;

    internal Review(Reading reading, ProgramProfile profile)
    {
        Reading = reading;
        Profile = profile;
        Voltages = [reading.PackMv, .. reading.CellsMv];
    }

    internal void Consume()
    {
        if (Interlocked.Exchange(ref used, 1) != 0 || Environment.TickCount64 - created > 30000)
            throw new InvalidOperationException("Review expired or already used.");
    }
}

public sealed partial class Charger(IReportTransport transport, ChargerVariant variant = ChargerVariant.Auto, int channel = 0)
{
    private byte[] Query(byte command, int length)
    {
        var b = transport.Exchange(Frame(command));
        int end = length + 2;
        if (b.Length < end + 2 || b[0] != 15 || b[1] != length || b[2] != command ||
            b[end] != 255 || b[end + 1] != 255 || Sum(b.AsSpan(2, length - 1)) != b[end - 1])
            throw new IOException("Invalid charger response. Check USB and power.");
        return b;
    }

    private static byte Sum(ReadOnlySpan<byte> bytes)
    {
        int total = 0;
        foreach (byte value in bytes) total += value;
        return unchecked((byte)total);
    }

    private static byte[] Frame(byte command, byte selector = 0, params byte[] payload)
    {
        var report = new byte[65];
        report[1] = 15;
        report[2] = checked((byte)(payload.Length + 3));
        report[3] = command;
        report[4] = selector;
        payload.CopyTo(report, 5);
        int check = 5 + payload.Length;
        report[check] = Sum(report.AsSpan(3, check - 3));
        report[check + 1] = report[check + 2] = 255;
        return report;
    }

    public DeviceInfo Identify()
    {
        if (channel is < 0 or > 3) throw new ArgumentOutOfRangeException(nameof(channel));
        byte[] raw;
        try { raw = transport.Exchange(Frame(0x57, (byte)(channel == 0 ? 0 : 1 << channel))); }
        catch (IOException) when (channel == 0 && variant == ChargerVariant.Auto)
        {
            // Some channel-aware chargers require a nonzero mask even for identity.
            raw = transport.Exchange(Frame(0x57, 1));
        }
        byte[] data = DecodeReport(raw, 0x57, channel, true);
        int start = data.Length > 0 && data[0] == 0 ? 1 : 0;
        if (data.Length < start + 15) throw new IOException("Incomplete device identity.");
        var normalized = new byte[20];
        data.AsSpan(start, 15).CopyTo(normalized.AsSpan(5));
        var device = DeviceInfo.Decode(normalized, variant);
        if (channel >= device.Outputs) throw new ArgumentException("Selected output is not available on this model.");
        return device with { Channel = channel };
    }

    public ProgramStatus ReadProgramStatus()
    {
        var device = Identify();
        if (device.Addressed) return AddressedStatus(device);
        if (device.Model != "100084")
            throw new InvalidOperationException("The 5F layout has only been observed on core 100084.");
        var response = Query(0x5f, 15);
        return new ProgramStatus(device, response[4], response[8] * 100, response[9] * 100);
    }

    private void Write(byte[] frame)
    {
        var response = transport.Exchange(frame);
        if (response is [0, 0xf0, 0xff, 0xff, ..]) return;
        if (response is [15, ..] && response.Length >= 7)
        {
            DecodeReport(response, 0xf0, channel);
            return;
        }
        if (response is not [0xf0, 0xff, 0xff, ..])
            throw new IOException("Command unconfirmed. Check the physical charger before retrying.");
    }

    private static int Word(byte[] b, int index) => BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(index));

    public Reading Read() => ReadMeasurements(Identify());

    private Reading ReadMeasurements(DeviceInfo device)
    {
        if (device.Addressed) return ReadAddressed(device);
        var v = Query(0x5a, 37);
        return WithState(new Reading(Word(v, 18), Enumerable.Range(0, device.BalanceChannels).Select(i => Word(v, 20 + i * 2)).ToArray(),
            v[4], v[5] == 1, Word(v, 6), v[8] == 1, Word(v, 9), v[11] == 1, v[12] == 1,
            Word(v, 13), v[17], "Unknown") { Device = device });
    }

    private Reading WithState(Reading result)
    {
        var state = ReadActivity(result.Device);
        return result with
        {
            State = state.State, FaultCode = state.FaultCode, CurrentMa = state.CurrentMa,
            ElapsedSeconds = state.ElapsedSeconds, TransferredMah = state.TransferredMah,
            OutputMv = state.OutputMv, ExternalTemperatureC = state.ExternalTemperatureC,
            InternalTemperatureC = state.InternalTemperatureC, ResistanceMilliohms = state.ResistanceMilliohms,
            RunningCellsMv = state.RunningCellsMv
        };
    }

    /// <summary>Read identity and operating state without requesting the system settings report.</summary>
    public Activity ReadActivity() => ReadActivity(Identify());

    private Activity ReadActivity(DeviceInfo device)
    {
        if (device.Addressed) return AddressedActivity(device);
        var s = Query(0x55, 34);
        // Idle reports contain stale bytes after the state.
        return s[4] switch
        {
            1 => new Activity(device, "Running", CurrentMa: Word(s, 11), ElapsedSeconds: Word(s, 7),
                TransferredMah: Word(s, 5), OutputMv: Word(s, 9),
                ExternalTemperatureC: s[13], InternalTemperatureC: s[14],
                ResistanceMilliohms: Word(s, 15),
                RunningCellsMv: Enumerable.Range(0, device.BalanceChannels).Select(i => Word(s, 17 + 2 * i)).ToArray()),
            2 => new Activity(device, "Idle"),
            3 => new Activity(device, "Finished"),
            4 => new Activity(device, "Fault", FaultCode: Word(s, 5)),
            _ => new Activity(device, "Unknown")
        };
    }

    public Review Review(ProgramProfile profile)
    {
        var reading = Read();
        profile.Encode(reading);
        return new Review(reading, profile);
    }

    // Call only after explicit operator confirmation on the same physical device.
    public Reading Start(Review review)
    {
        review.Consume();
        var reading = Read();
        if (reading.Device != review.Reading.Device)
            throw new InvalidOperationException("Charger changed. Review again.");
        if (reading.ProgramStatus is { } currentStatus && review.Reading.ProgramStatus is { } oldStatus &&
            (currentStatus.ReportedChargeMa != oldStatus.ReportedChargeMa ||
             currentStatus.ReportedDischargeMa != oldStatus.ReportedDischargeMa || currentStatus.RawMode != oldStatus.RawMode))
            throw new InvalidOperationException("Output limits or program changed. Review again.");
        var payload = review.Profile.Encode(reading);
        int[] current = [reading.PackMv, .. reading.CellsMv];
        if (current.Where((v, i) => Math.Abs(v - review.Voltages[i]) > 30).Any())
            throw new InvalidOperationException("Battery changed. Review again.");
        Write(Frame(5, reading.Device.Mask, payload));
        return (reading.Device.Addressed ? ReadMeasurements(Identify()) : WithState(reading)) with { Acknowledged = true };
    }

    public Reading Stop()
    {
        var device = Identify();
        Write(Frame(0xfe, device.Mask));
        return ReadMeasurements(device);
    }

    public Reading Save(Setting setting)
    {
        var before = Read();
        if (!before.Device.SupportsSettings) throw new InvalidOperationException("Settings writes are unverified on this model.");
        if (before.State != "Idle") throw new InvalidOperationException("Stop the program before editing settings.");
        var (selector, payload) = setting.Encode();
        if (setting.Matches(before)) return before;
        Write(Frame(0x11, selector, [(byte)before.Device.Channel, .. payload]));
        var after = Read();
        if (before.Device != after.Device || !setting.Matches(after)) throw new IOException("Setting did not read back. Check the physical charger.");
        return after;
    }

    public Reading FactoryReset(string confirmation)
    {
        var r = Read();
        if (!r.Device.SupportsReset) throw new InvalidOperationException("Reset is unverified on this model.");
        if (confirmation != "RESET" || r.State != "Idle" || r.PackMv >= 100 || r.CellsMv.Any(v => v >= 500))
            throw new InvalidOperationException("Stop, disconnect the battery and type RESET to restore factory settings.");
        Write(Frame(0x11, 0x15, 0));
        return Read();
    }
}

public abstract record Setting
{
    private Setting() { }
    public sealed record Rest(int Minutes) : Setting;
    public sealed record Timer(bool Enabled, int Minutes) : Setting;
    public sealed record Capacity(bool Enabled, int Mah) : Setting;
    public sealed record Sound(bool KeyBeep, bool Buzzer) : Setting;
    public sealed record Temperature(int Celsius) : Setting;

    internal bool Matches(Reading r) => this switch
    {
        Rest x => x.Minutes == r.RestMinutes,
        Timer x => x.Enabled == r.TimerEnabled && x.Minutes == r.TimerLimit,
        Capacity x => x.Enabled == r.CapacityEnabled && x.Mah == r.CapacityLimit,
        Sound x => x.KeyBeep == r.KeyBeep && x.Buzzer == r.Buzzer,
        Temperature x => x.Celsius == r.TemperatureLimit,
        _ => false
    };

    private static byte[] Limit(bool enabled, int value) =>
        [Convert.ToByte(enabled), (byte)(value >> 8), (byte)(value & 255)];

    internal (byte Selector, byte[] Payload) Encode() => this switch
    {
        Rest { Minutes: >= 1 and <= 60 } x => (0, [(byte)x.Minutes]),
        Timer { Minutes: >= 1 and <= 720 } x => (1, Limit(x.Enabled, x.Minutes)),
        Capacity { Mah: >= 100 and <= 50000 } x => (2, Limit(x.Enabled, x.Mah)),
        Sound x => (3, [Convert.ToByte(x.KeyBeep), Convert.ToByte(x.Buzzer)]),
        Temperature { Celsius: >= 20 and <= 80 } x => (5, [(byte)x.Celsius]),
        _ => throw new ArgumentOutOfRangeException(nameof(Setting), "Check the setting range.")
    };
}
