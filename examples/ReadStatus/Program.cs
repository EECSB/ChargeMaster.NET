using ChargeMaster;
using System.Text.Json;

if (args is ["--models"])
{
    foreach (var m in ChargerModel.All) Console.WriteLine($"{m.Core}  {m.Name,-25} {m.Outputs} output(s)   Simulation only");
    Console.WriteLine("Only Turnigy Accucel-6 idle readings on core 100084 have physical evidence.");
    return 0;
}
int channel = 0;
if (args is ["--channel", [>= 'A' and <= 'D'], ..])
{
    channel = args[1][0] - 'A';
    args = args[2..];
}
if (args.Length is < 1 or > 2 || args.Length == 2 && args[1] is not ("--verify" or "--program" or "--chart" or "--watch" or "--info" or "--activity" or "--csv"))
{
    Console.Error.WriteLine("Usage: ReadStatus --list | --models OR ReadStatus [--channel A-D] <Linux USB port, e.g. 1-2.3> [--verify|--info|--activity|--program|--watch|--chart|--csv]");
    return 2;
}

try
{
    if (args is ["--list"])
    {
        Console.WriteLine(JsonSerializer.Serialize(LinuxHid.Discover().ToArray()));
        return 0;
    }
    using var hid = new LinuxHid(args[0]);
    if (args is [_, "--verify"]) return HardwareReport.Run(hid, Console.Out, channel);
    var charger = new Charger(hid, channel: channel);
    if (args.Length == 1 || args[1] is "--info" or "--activity" or "--program")
    {
        object value = args switch
        {
            [_, "--info"] => charger.Identify(),
            [_, "--activity"] => charger.ReadActivity(),
            [_, "--program"] => charger.ReadProgramStatus(),
            _ => charger.Read()
        };
        Console.WriteLine(JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    using var cancel = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
    Dashboard? chart = args[1] == "--chart" ? new Dashboard() : null;
    if (chart != null && (Console.IsOutputRedirected || Console.IsInputRedirected))
        throw new InvalidOperationException("Chart mode needs an interactive terminal.");
    bool csv = args[1] == "--csv";
    if (csv) Console.WriteLine("utc,event,model,state,pack_mV,output_mV,current_mA,output_W,elapsed_s,capacity_mAh,internal_C,external_C,resistance_mOhm,fault,cell1_mV,cell2_mV,cell3_mV,cell4_mV,cell5_mV,cell6_mV,cell7_mV,cell8_mV");
    await foreach (var sample in charger.WatchAsync(cancellationToken: cancel.Token))
    {
        var r = sample.Reading;
        if (chart != null)
        {
            if (!chart.Draw(sample)) break;
        }
        else if (csv)
        {
            var cells = r.RunningCellsMv ?? r.CellsMv;
            Console.WriteLine(string.Join(",", sample.Timestamp.ToString("O"), sample.Change, r.Model, r.State, r.PackMv,
                r.OutputMv, r.CurrentMa, r.OutputWatts?.ToString(System.Globalization.CultureInfo.InvariantCulture), r.ElapsedSeconds, r.TransferredMah, r.InternalTemperatureC, r.ExternalTemperatureC,
                r.ResistanceMilliohms, r.FaultCode, string.Join(",", cells) + new string(',', 8 - cells.Length)));
        }
        else Console.WriteLine(JsonSerializer.Serialize(sample, new JsonSerializerOptions
        {
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
        }));
        if (sample.Change is Change.Finished or Change.Fault)
            Console.Error.WriteLine($"{sample.Timestamp:T} {r.Device.Name} {r.State} {r.FaultMessage}");
    }
    return 0;
}
catch (OperationCanceledException) { return 0; }
catch (Exception e) when (e is IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}
