using System.Buffers.Binary;
using System.Text.Json.Serialization;

namespace ChargeMaster;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ProgramProfile(string Chemistry, int Cells, string Mode, int Current,
    int? Drain = null, int Cutoff = 0, int End = 0, int Peak = 4, int Repeats = 1,
    int Direction = 0, int Trickle = 0, int Charge = 100, int Capacity = 0, int Rated = 0, int CycleDelayMinutes = 0)
{
    // Per-cell limits in mV. The discharge endpoint can differ from the lower pack check.
    internal byte[] Encode(Reading reading)
    {
        var device = reading.Device;
        Require(device.HasBatteryPrograms, "This device is a power accessory.");
        int maxCharge = reading.ProgramStatus?.ReportedChargeMa ?? device.MaxChargeMa;
        int maxDischarge = reading.ProgramStatus?.ReportedDischargeMa ?? device.MaxDischargeMa;
        var (chem, low, high, limit) = Chemistry switch
        {
            "LiPo" => (0, 3000, 4200, 3200),
            "LiIon" => (1, 2900, 4100, 3200),
            "LiFe" => (2, 2600, 3600, 2900),
            "LiHV" => (3, 3000, 4350, 3300),
            "NiMH" => (4, 100, 1600, 1100),
            "NiCd" => (5, 100, 1600, 1100),
            "Pb" => (6, 1800, 2400, 1800),
            "Smart/DJI" when device.Addressed => (7, 3000, 4200, 3200),
            _ => throw new ArgumentException("Unsupported chemistry.")
        };
        bool lithium = chem < 4 || chem == 7, nickel = chem is 4 or 5;
        string[] modes = chem == 7 ? ["Storage", "Charge"] : lithium ? ["Charge", "Discharge", "Storage", "Fast Charge", "Balance"]
            : nickel ? ["Charge", "Auto Charge", "Discharge", "Re-Peak", "Cycle"]
            : device.Addressed ? ["Charge", "Discharge", "AGM Charge", "Cold Charge"] : ["Charge", "Discharge"];
        int mode = Array.IndexOf(modes, Mode);
        Require(mode >= 0, "Unsupported program for this chemistry.");
        Require(Cells >= 1 && Cells <= (lithium ? device.BalanceChannels : nickel ? device.MaxNickelCells : device.MaxLeadCells), "Invalid cell count.");
        Require(Mode != "Balance" || Cells > 1, "Balance requires at least two cells.");
        int charge = Mode == "Discharge" ? Charge : Current;
        int drain = Mode == "Discharge" ? Current :
            Drain ?? (Mode is "Storage" or "Cycle" ? Math.Min(Current, maxDischarge) : 100);
        Require(charge >= 100 && charge <= maxCharge && drain >= 100 && drain <= maxDischarge &&
            charge % 100 == 0 && drain % 100 == 0, "Invalid charge or discharge current.");
        if (device.Variant == ChargerVariant.Ultimate1000W)
            limit = Chemistry switch { "LiIon" => 3100, "LiFe" => 2800, "LiHV" => 3000, "NiMH" or "NiCd" => 900, _ => limit };
        int cutoff = Cutoff != 0 ? Cutoff : Mode is "Cycle" or "Re-Peak" ? 900 : limit;
        Require(cutoff >= low && cutoff <= limit, "Invalid discharge endpoint.");
        int end = nickel ? Peak : !lithium ? 0 : End == 0 ? high : End;
        if (nickel) Require(end is >= 4 and <= 15, "Invalid delta peak.");
        if (lithium) Require(end >= high - 100 && end <= high, "Invalid charge endpoint.");

        Require(reading.State == "Idle", "Charger must be idle.");
        int channels = lithium && Cells > 1 ? Cells : 0;
        Require(reading.CellsMv.Take(channels).All(v => v >= 500) &&
            reading.CellsMv.Skip(channels).All(v => v < 500), "Balance inputs do not match the selected pack.");
        double min = (double)reading.PackMv / Cells, max = min;
        if (channels > 0)
        {
            var cells = reading.CellsMv[..channels];
            Require(Math.Abs(cells.Sum() - reading.PackMv) <= 100, "Main and balance voltages disagree.");
            min = cells.Min();
            max = cells.Max();
        }
        Require(reading.PackMv >= 100 && min >= low && max <= high, "Voltage outside the selected profile.");
        Require(Mode != "Discharge" || min > cutoff, "Already at the discharge cutoff.");
        if (lithium && Mode is "Charge" or "Fast Charge" or "Balance")
            Require(max < end, "Already at the charge endpoint.");

        byte[] data = new byte[19];
        data[0] = (byte)chem;
        data[1] = (byte)Cells;
        data[2] = (byte)mode;
        void Put(int index, int value) => BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(index), checked((ushort)value));
        int scale = device.Addressed ? 10 : 1;
        Put(3, charge / scale);
        Put(5, drain / scale);
        Put(7, cutoff);
        Put(9, end);
        if (nickel)
        {
            Require(Trickle >= 0 && Trickle % 50 == 0 && Trickle <= (device.Variant == ChargerVariant.Ultimate1000W ? 300 : 200), "Invalid trickle current.");
            Put(13, Trickle);
            if (Mode is "Cycle" or "Re-Peak")
            {
                Require(Repeats >= 1 && Repeats <= (Mode == "Cycle" ? 5 : 3), "Invalid count.");
                if (Mode == "Cycle")
                {
                    Require(Direction is 0 or 1, "Invalid cycle direction.");
                    data[11] = (byte)Direction;
                    data[12] = (byte)Repeats;
                }
                else data[11] = (byte)Repeats;
            }
        }
        if (device.Addressed && Mode == "Cycle")
        {
            Require(Direction == 0, "The addressed cycle format uses count and delay, without a direction field.");
            Require(CycleDelayMinutes is >= 0 and <= 60, "Invalid cycle delay.");
            data[11] = (byte)Repeats;
            data[12] = (byte)CycleDelayMinutes;
        }
        return data;
    }

    private static void Require(bool ok, string error)
    {
        if (!ok) throw new ArgumentException(error);
    }
}
