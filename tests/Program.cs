using ChargeMaster;
using System.Text.Json;

int count = 0;
void Check(bool ok)
{
    if (!ok) throw new Exception($"Check {count + 1} failed.");
    count++;
}

void Reject(Action action)
{
    try { action(); }
    catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException or JsonException)
    {
        count++;
        return;
    }
    throw new Exception($"Expected rejection at {count + 1}.");
}

void Frame(byte[] actual, string expected) =>
    Check(Convert.ToHexString(actual) == ("00" + expected.ToUpperInvariant()).PadRight(130, '0'));

var idle = new Fixture().Device.Read();
Check(idle is { State: "Idle", PackMv: 5, TimerMinutes: 250, CapacityMah: 8000, InputCutoffMv: 11000,
    CellsMv: [303,303,298,297,300,288], CurrentMa: null, ElapsedSeconds: null });
var corrupt = new Fixture();
corrupt.Identity[10]++;
Fixture.Checksum(corrupt.Identity);
Reject(() => corrupt.Device.Stop());
Check(corrupt.Sent.Count == 1);
foreach (var index in new[] {0,1,2,11,38,40})
{
    var f = new Fixture();
    f.Volts[index]++;
    Reject(() => f.Device.Read());
}
Reject(() => new Fixture { Volts = [] }.Device.Read());
var running = new Fixture();
running.State[4] = 1;
running.State[11] = 1;
running.State[12] = 0;
Fixture.Checksum(running.State);
Check(running.Device.Read() is { State: "Running", CurrentMa: 256 });
Reject(() => running.Device.Save(new Setting.Rest(11)));
Check(running.Sent.All(b => b[3] != 17));
var two = new ProgramProfile("LiPo", 2, "Balance", 500);
Fixture Pack() => new Fixture().Pack(7600,3800,3800);
var changed = Pack();
var reviewed = changed.Device.Review(two);
Check(changed.Sent.Select(b => b[3]).SequenceEqual(new byte[] {87,90,85}));
changed.Pack(7650,3800,3850);
Reject(() => changed.Device.Start(reviewed));
changed.Pack(7600,3800,3800);
Reject(() => changed.Device.Start(reviewed));
Check(changed.Sent.All(b => b[3] != 5));
foreach (var p in new[] { two with { Chemistry = "Unknown" }, two with { Cells = 1 }, two with { Cells = 3 },
    two with { Current = 0 }, two with { Current = 10100 }, two with { Current = 105 }, two with { Mode = "Fast" },
    two with { Drain = 2100, Mode = "Storage" }, two with { Cutoff = 2400 } })
    Reject(() => Pack().Device.Review(p));
foreach (var f in new[] {new Fixture(), new Fixture().Pack(7600,3200,4400), new Fixture().Pack(7600,3800,3800,3800),
    new Fixture().Pack(7300,3800,3800), running.Pack(7600,3800,3800)})
    Reject(() => f.Device.Review(two));
Reject(() => JsonSerializer.Deserialize<ProgramProfile>("""{"Current":true}"""));
Reject(() => JsonSerializer.Deserialize<ProgramProfile>("""{"command":5}"""));
var one = new ProgramProfile("LiPo",1,"Charge",100);
foreach (int mv in new[] {5,2900,4200,7400}) Reject(() => new Fixture().Pack(mv).Device.Review(one));
Reject(() => new Fixture().Pack(3461,3461).Device.Review(one));
Reject(() => new Fixture().Pack(3461).Device.Review(one with {Mode = "Auto Charge"}));

byte[] Start(Fixture f, ProgramProfile p)
{
    int initial = f.Sent.Count;
    var d = f.Device;
    var review = d.Review(p);
    Check(d.Start(review).Acknowledged);
    Reject(() => d.Start(review));
    return f.Sent.Skip(initial).Single(x => x[3] == 5);
}
foreach (var (id, mode) in new[] {"Charge","Discharge","Storage","Fast Charge","Balance"}.Index())
{
    Check(Start(Pack(), two with {Mode = mode})[7] == id);
    if (id < 4) Check(Start(new Fixture().Pack(3461), one with {Mode = mode})[7] == id);
}
var ni = new ProgramProfile("NiMH",3,"Charge",100);
foreach (var (id, mode) in new[] {"Charge","Auto Charge","Discharge","Re-Peak","Cycle"}.Index())
    foreach (var chemistry in new[] {"NiMH","NiCd"})
    {
        var b = Start(new Fixture().Pack(3600), ni with {Chemistry = chemistry, Mode = mode});
        Check(b[5] == (chemistry == "NiMH" ? 4 : 5) && b[7] == id);
    }
foreach (var p in new[] {ni with {Peak = 20}, ni with {Cells = 16}, ni with {Mode = "Balance"},
    ni with {Mode = "Cycle", Direction = 2}, ni with {Mode = "Re-Peak", Repeats = 4}, ni with {Trickle = 25}})
    Reject(() => new Fixture().Pack(3600).Device.Review(p));

Frame(Start(Pack(), two with {Mode="Discharge",Charge=2200,Current=2000,Cutoff=3190,End=4190}),"0f160500000201089807d00c76105e00000000000000006fffff");
Frame(Start(new Fixture().Pack(10400),new("Pb",5,"Charge",2000,1800)),"0F16050006050007D0070807080000000000000000000005FFFF");
Frame(Start(new Fixture().Pack(11400,3800,3800,3800),new("LiPo",3,"Charge",1100,1100)),"0F160500000300044C044C0C8010680000000000000000ACFFFF");
var trickle = ni with {Current = 2200, Drain = 2000, Trickle = 50};
foreach (var (p, expected) in new[] {
    (one, "0f160500000100006400640c8010680000000000000000d2ffff"),
    (ni with {Mode="Re-Peak",Repeats=2},"0f1605000403030064006403840004020000000000000064ffff"),
    (ni with {Mode="Cycle",Repeats=3},"0f1605000403040064006403840004000300000000000066ffff"),
    (ni with {Mode="Cycle",Direction=1,Repeats=4},"0f1605000403040064006403840004010400000000000068ffff"),
    (trickle,"0f160500040300089807d0044c0004000000320000000009ffff"),
    (trickle with {Mode="Auto Charge"},"0f160500040301089807d0044c000400000032000000000affff"),
    (trickle with {Mode="Discharge",Charge=2200,Current=2000},"0f160500040302089807d0044c000400000032000000000bffff")})
    Frame(Start(new Fixture().Pack(3600),p),expected);

foreach (var (setting, expected) in new (Setting,string)[] {
    (new Setting.Rest(11),"0f051100000b1cffff"), (new Setting.Timer(true,249),"0f071101000100f90cffff"),
    (new Setting.Capacity(true,7900),"0f07110200011edc0effff"), (new Setting.Sound(false,true),"0f06110300000115ffff"),
    (new Setting.Temperature(79),"0f051105004f65ffff")})
{
    var f = new Fixture();
    f.Device.Save(setting);
    f.Device.Save(setting);
    Frame(f.Sent.Single(b => b[3] == 17),expected);
    Reject(() => new Fixture {Apply=false}.Device.Save(setting));
}
Reject(() => new Fixture().Device.Save(new Setting.Rest(61)));
Reject(() => Pack().Device.FactoryReset("RESET"));
Reject(() => new Fixture().Device.FactoryReset("SAVE"));
Reject(() => new Fixture {Ack=false}.Device.Stop());
var reset = new Fixture();
reset.Device.FactoryReset("RESET");
Frame(reset.Sent.Single(b => b[3] == 17),"0f0411150026ffff");
var stopped = Pack();
stopped.Device.Stop();
Frame(stopped.Sent[1],"0f03fe00feffff");
// The B6 Mini shares an identifier with a higher-current Turnigy.
var shared = Pack();
Check(shared.Device.Identify() is { Model: "100084", Firmware: "1.12", HardwareRevision: 1, MaxChargeMa: 6000 });
Reject(() => shared.Device.Review(two with { Current = 6100 }));
var mini = new Charger(shared, ChargerVariant.B6Mini);
Check(mini.Identify().Name == "SkyRC B6 Mini");
Reject(() => mini.Review(two with { Current = 6100 }));
var turnigy = new Charger(shared, ChargerVariant.Accucel6_80W);
Check(turnigy.Review(two with { Current = 10000 }).Reading.Device.MaxChargeMa == 10000);
Reject(() => mini.Start(turnigy.Review(two)));
Reject(() => new Charger(shared, ChargerVariant.B6AcV2).Identify());

var ac = Pack().Model("100008");
Check(ac.Device.Identify() is { Variant: ChargerVariant.B6AcV2, BalanceChannels: 6, MaxDischargeMa: 2000 });
Reject(() => ac.Device.Review(two with { Current = 6100 }));
Reject(() => ac.Device.Review(two with { Cells = 7 }));
Check(ac.Device.Save(new Setting.Sound(false,true)).KeyBeep == false);
Check(Start(ac, two with { Current = 6000 })[7] == 4);
Reject(() => new Fixture().Model("100008").Device.FactoryReset("RESET"));
var swapped = Pack();
var beforeSwap = swapped.Device.Review(two);
swapped.Model("100008");
Reject(() => swapped.Device.Start(beforeSwap));
Check(swapped.Sent.All(x => x[3] != 5));

// Published Voltcraft 100069 identity and Li-ion command examples.
var volt = new Fixture { Identity = Convert.FromHexString("0f14570000313030303639010000040001060100c357ffff") };
Check(volt.Device.Identify() is { Model:"100069", CustomerId:4, Firmware:"1.06", HardwareRevision:1,
    BalanceChannels:8, MaxNickelCells:20, MaxLeadCells:12 });
Frame(Start(volt.Pack(3600), new("LiIon",1,"Charge",1500)), "0f16050001010005dc00640c1c1004000000000000000088ffff");
Reject(() => volt.Device.Save(new Setting.Rest(11)));
Reject(() => volt.Device.FactoryReset("RESET"));
Check(volt.Sent.All(b => b[3] != 17));
var eight = two with { Cells = 8, Current = 40000 };
volt.Pack(30400,3800,3800,3800,3800,3800,3800,3800,3800);
Check(volt.Device.Read().CellsMv is [3800,3800,3800,3800,3800,3800,3800,3800]);
Check(Start(volt,eight)[5..10] is [0,8,4,0x9c,0x40]);
Check(Start(volt,eight with { Mode = "Discharge", Current = 8000 })[10..12] is [0x1f,0x40]);
foreach (var p in new[] {eight with { Current=40100 }, eight with { Mode="Discharge",Current=8100 },
    eight with { Cells=9 }, eight with { Cells=6 }})
    Reject(() => volt.Device.Review(p));
volt.Pack(30400,3800,3800,3800,3800,3800,3800,3800,300);
Reject(() => volt.Device.Review(eight));
volt.UpdateState(1, 120);
Convert.FromHexString("000E0FA001F4181C003200010002000300040005000600070008").CopyTo(volt.State,7);
Fixture.Checksum(volt.State);
Check(volt.Device.Read() is { OutputMv:4000, CurrentMa:500, ExternalTemperatureC:24, InternalTemperatureC:28,
    ResistanceMilliohms:50, RunningCellsMv: [1,2,3,4,5,6,7,8] });
volt.Sent.Clear();
Check(volt.Device.ReadActivity() is { CurrentMa:500, RunningCellsMv.Length:8 });
Check(volt.Sent.Select(b => b[3]).SequenceEqual(new byte[] {87,85}));
volt.UpdateState(2);
Check(volt.Device.Read() is { OutputMv:null, RunningCellsMv:null, InternalTemperatureC:null });
Check(ChargerFault.Describe(0x700).Contains("polarity"));
Check(ChargerFault.Describe(0xffff).Contains("FFFF"));

using var cancel = new CancellationTokenSource();
var peer = new Fixture();
await using var watch = peer.Device.WatchAsync(TimeSpan.FromMilliseconds(100), cancel.Token).GetAsyncEnumerator();
foreach (var (state,expected) in new[] { (2,Change.Connected), (1,Change.Started), (1,Change.Sample),
    (3,Change.Finished), (3,Change.Sample), (4,Change.Fault), (2,Change.Recovered), (1,Change.Started), (2,Change.Stopped) })
{
    peer.UpdateState(state, 14);
    Check(await watch.MoveNextAsync() && watch.Current.Change == expected);
    if (state == 4) Check(watch.Current.Reading.FaultMessage == "No battery detected");
}
cancel.Cancel();
try { await watch.MoveNextAsync(); Check(false); }
catch (OperationCanceledException) { Check(true); }
Check(peer.Sent.All(b => b[3] is 87 or 90 or 85));

var report = new Fixture();
Check(report.Device.ReadProgramStatus() is { RawMode: 2, ReportedChargeMa: 6000, ReportedDischargeMa: 2000 });
Frame(report.Sent[1], "0f035f005fffff");
report.ProgramStatus[8]++;
Reject(() => report.Device.ReadProgramStatus());
var wrongModel = new Fixture().Model("100069");
Reject(() => wrongModel.Device.ReadProgramStatus());
Check(wrongModel.Sent.Count == 1 && wrongModel.Sent[0][3] == 87);
Check(report.Device.Read().OutputWatts == null);
Check(new Activity(report.Device.Identify(), "Running", CurrentMa:40000, OutputMv:60000).OutputWatts == 2400m);
Check(new Activity(report.Device.Identify(), "Running", CurrentMa:500, OutputMv:4100).OutputWatts == 2.05m);

foreach (string core in new[] { "100084", "100008", "100069" })
{
    var f = new Fixture().Model(core).Pack(5, 300, 300, 300, 300, 300, 300, 300, 300);
    using var output = new StringWriter();
    Check(HardwareReport.Run(f, output) == 0);
    Check(output.ToString().Contains(core) && output.ToString().Contains("[fill in]"));
    Check(f.Sent.All(x => x[3] is 87 or 85 or 90 or 95));
    Check(f.Sent.Any(x => x[3] == 95) == (core == "100084"));
}
var busy = new Fixture();
busy.UpdateState(1);
Check(HardwareReport.Run(busy, TextWriter.Null) == 3 && busy.Sent.All(x => x[3] is 85 or 87));
var attached = Pack();
Check(HardwareReport.Run(attached, TextWriter.Null) == 3 && attached.Sent.All(x => x[3] != 95));
Check(HardwareReport.Run(new Fixture().Model("999999"), TextWriter.Null) == 3);
Check(HardwareReport.Run(new Fixture { ProgramStatus = [] }, TextWriter.Null) == 3);
var blocked = new Fixture();
var filter = new HardwareReport.QueriesOnly(blocked);
foreach (byte code in new byte[] { 5, 17, 254, 136 })
{
    var command = new byte[65];
    new byte[] { 0, 15, 3, code, 0, code, 255, 255 }.CopyTo(command, 0);
    Reject(() => filter.Exchange(command));
}
var tampered = (byte[])report.Sent[0].Clone();
tampered[^1] = 1;
Reject(() => filter.Exchange(tampered));
Check(blocked.Sent.Count == 0);

Check(ChargerModel.All.Count == 46 && ChargerModel.All.DistinctBy(m => m.Core).Count() == 46);
foreach (var model in ChargerModel.All.Where(m => m.Core is not ("100084" or "100008" or "100069")))
{
    for (int i = 0; i < model.Outputs; i++)
    {
        var f = new ChannelFixture(model.Core,i);
        var d = new Charger(f, channel:i);
        var r = d.Read();
        Check(r.Device.Model == model.Core && r.Device.Channel == i && r.Device.Outputs == model.Outputs);
        Check(r.State == "Idle" && r.ProgramStatus?.ReportedChargeMa == 10000 && r.AcPowerWatts == 50);
        Check(r.TimerMinutes == 120 && r.CapacityMah == 8000 && r.NiCdPeakMv == 5 && r.InputCutoffMv == 11000);
        f.Direct = true;
        Check(d.Read().Device == r.Device);
        f.Direct = false;
        if (r.Device.HasBatteryPrograms)
        {
            Check(d.Start(d.Review(one with { Current=1200 })).State == "Running");
            var sent = f.Sent.Single(x => x[3] == 5);
            Check(sent[4] == (1 << i) && sent[8] == 0 && sent[9] == 120);
            Check(d.Stop().State == "Idle");
            Check(f.Sent.Single(x => x[3] == 254)[4] == (1 << i));
        }
        else Reject(() => d.Review(one));
        f.Voltage = 0;
        Check(HardwareReport.Run(f, TextWriter.Null,i) == 0);
    }
}
var q = new ChannelFixture("100197",3);
var qd = new Charger(q, channel:3);
Check(qd.Save(new Setting.Timer(false, 85)).TimerLimit == 85);
Check(qd.Save(new Setting.Capacity(true, 4500)).CapacityMah == 4500);
Check(qd.Save(new Setting.Sound(false,true)).KeyBeep == false);
Check(qd.Save(new Setting.Rest(11)).RestMinutes == 11);
Check(qd.Save(new Setting.Temperature(58)).TemperatureLimit == 58);
Check(q.Sent.Where(b=>b[3] == 17).All(b=>b[5] == 3));
q.Error = 128;
Check(qd.Read().FaultMessage == "Internal overtemperature");
q.Error = 159;
Check(qd.Read().FaultMessage == "Other error");
q.Error = 0;
q.Compact = true;
Check(qd.ReadProgramStatus().ReportedDischargeMa == 2000);
var qc = qd.Review(one);
Reject(() => new Charger(new ChannelFixture("100197",0)).Start(qc));
qc = qd.Review(one);
q.MaxCharge = 75;
Reject(() => qd.Start(qc));
Check(q.Sent.All(x=>x[3] != 5));
foreach (var bad in new[] {new ChannelFixture("100197",0){WrongOutput=true},new ChannelFixture("100197",0){Short=true},
    new ChannelFixture("100197",0){BadChecksum=true},new ChannelFixture("100197",0){WrongOutput=true,Direct=true}})
    Reject(() => new Charger(bad).Read());
Reject(() => new Charger(q, channel:4).Read());
Reject(() => new Charger(new ChannelFixture("100198",1),channel:1).Read());
foreach(var (chem,mode,mv,number) in new[]{("Pb","AGM Charge",2100,2),("Pb","Cold Charge",2100,3),
    ("Smart/DJI","Storage",3800,0),("Smart/DJI","Charge",3800,1)})
{
    var model = new ChannelFixture("100182",1) { Voltage=mv };
    var ch = new Charger(model,channel:1);
    ch.Start(ch.Review(new(chem,1,mode,500)));
    Check(model.Sent.Single(b=>b[3]==5)[7] == number);
}

Console.WriteLine($"{count} protocol checks passed.");
