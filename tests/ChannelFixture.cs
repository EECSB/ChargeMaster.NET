using System.Buffers.Binary;
using System.Text;
using ChargeMaster;

internal sealed class ChannelFixture(string model, int output) : IReportTransport
{
    internal List<byte[]> Sent = [];
    internal bool Direct, WrongOutput, BadChecksum, Short, Running, Compact;
    internal byte Error;
    internal int Voltage = 3800;
    internal byte MaxCharge = 100;
    private readonly byte[] system = [1,1,1,1,0,0x1f,0x40,0,120,65,10,11,4,5,50,1];

    public byte[] Exchange(byte[] request)
    {
        Sent.Add(request);
        byte command = request[3];
        int mask = 1 << output;
        if (command == 17)
        {
            if (request[5] != output) throw new Exception("Wrong settings output");
            switch (request[4])
            {
                case 0: system[10] = request[6]; break;
                case 1: system[3] = request[6]; Array.Copy(request,7,system,7,2); break;
                case 2: system[2] = request[6]; Array.Copy(request,7,system,5,2); break;
                case 3: system[0] = request[6]; system[1] = request[7]; break;
                case 5: system[9] = request[6]; break;
                default: throw new Exception("Wrong setting");
            }
            return [240,255,255];
        }
        if (request[4] != mask && !(command == 87 && output == 0 && request[4] == 0))
            throw new Exception("Wrong channel mask");
        if (command is 5 or 254)
        {
            Running = command == 5;
            return [240,255,255];
        }
        byte[] data;
        switch (command)
        {
            case 87:
                data = new byte[16];
                Encoding.ASCII.GetBytes(model).CopyTo(data,0);
                data[11] = 2;
                data[12] = 11;
                break;
            case 85:
                data = new byte[25];
                data[0] = Error != 0 ? Error : Running ? (byte)2 : (byte)0;
                BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(3),(ushort)Voltage);
                data[2] = 11;
                data[5] = 4;
                data[9] = 27;
                data[10] = 28;
                data[12] = 13;
                break;
            case 90: data = system; break;
            case 95:
                data = new byte[Compact ? 12 : 28];
                data[Compact ? 4 : 26] = MaxCharge;
                data[Compact ? 5 : 27] = 20;
                break;
            default: throw new Exception("Unexpected command");
        }
        if (Short) data = data[..2];
        if (Direct) return [command,(byte)(WrongOutput ? output + 1 : output),..data];
        byte[] reply = [15,(byte)(data.Length + 3),command,(byte)(WrongOutput ? 16 : mask),..data,0,255,255];
        Fixture.Checksum(reply);
        if (BadChecksum) reply[^3]++;
        return reply;
    }
}
