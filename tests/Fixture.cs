using System.Buffers.Binary;
using ChargeMaster;

// Deterministic HID peer. No device discovery or live USB writes.
sealed class Fixture : IReportTransport
{
    internal byte[] Identity = Convert.FromHexString("0f145700003130303038340100000000010c0108bc57ffff");
    internal byte[] Volts = Convert.FromHexString("0f255a000a0100fa011f4001012af80000500005012f012f012a0129012c01200001002effff68ffff");
    internal byte[] State = Convert.FromHexString("0f225500020000303038340100000000010c0108bc57ffff012c012a012c0120000100f2ffff");
    internal List<byte[]> Sent = [];
    internal bool Apply = true;
    internal bool Ack = true;
    internal byte[] ProgramStatus = Convert.FromHexString("0f0f5f00020000003c1401020e07ffffc7ffff");
    internal Charger Device => new(this);
    internal Fixture Model(string id)
    {
        System.Text.Encoding.ASCII.GetBytes(id).CopyTo(Identity, 5);
        Checksum(Identity);
        return this;
    }

    internal void UpdateState(int state, int code = 0)
    {
        State[4] = (byte)state;
        BinaryPrimitives.WriteUInt16BigEndian(State.AsSpan(5), (ushort)code);
        Checksum(State);
    }

    internal static void Checksum(byte[] b) => b[^3] = (byte)(b[2..^3].Sum(x => x) % 256);

    internal Fixture Pack(int total, params int[] cells)
    {
        BinaryPrimitives.WriteUInt16BigEndian(Volts.AsSpan(18), (ushort)total);
        for (int i = 0; i < cells.Length || i < 6; i++)
            BinaryPrimitives.WriteUInt16BigEndian(Volts.AsSpan(20 + 2 * i), (ushort)(i < cells.Length ? cells[i] : 300));
        Checksum(Volts);
        return this;
    }

    public byte[] Exchange(byte[] report)
    {
        Sent.Add(report);
        if (report.Length != 65 || report[0] != 0) throw new Exception("Invalid HID report");
        if (report[3] == 17 && Apply && Ack)
        {
            var (offset, count) = report[4] switch
            {
                0 => (4,1), 1 => (5,3), 2 => (8,3), 3 => (11,2), 5 => (17,1), 21 => (0,0),
                _ => throw new Exception("Unexpected selector")
            };
            Array.Copy(report, 6, Volts, offset, count);
            Checksum(Volts);
        }
        return report[3] switch
        {
            87 => Identity, 90 => Volts, 85 => State, 95 => ProgramStatus,
            5 or 17 or 254 => Ack ? [240,255,255] : [0],
            _ => throw new Exception("Unexpected operation")
        };
    }
}
