using ChargeMaster;

internal sealed class Dashboard
{
    private readonly Queue<Reading> history = new();
    private readonly (string Label, Func<Reading, int?> Value)[] lines =
    [
        ("Voltage mV", r => r.OutputMv ?? r.PackMv),
        ("Current mA", r => r.CurrentMa),
        ("Capacity mAh", r => r.TransferredMah),
        ("Internal °C", r => r.InternalTemperatureC),
        ("External °C", r => r.ExternalTemperatureC)
    ];
    private readonly HashSet<int> hidden = [];

    internal bool Draw(Observation sample)
    {
        while (Console.KeyAvailable)
        {
            char key = Console.ReadKey(true).KeyChar;
            if (key is 'q' or 'Q') return false;
            int index = key - '1';
            if (index >= 0 && index < lines.Length && !hidden.Add(index)) hidden.Remove(index);
        }
        var r = sample.Reading;
        if (sample.Change == Change.Started) history.Clear();
        history.Enqueue(r);
        if (history.Count > 60) history.Dequeue();
        Console.Clear();
        Console.WriteLine($"{r.Device.Name}   {r.Device.Firmware}   {sample.Timestamp:T}   {r.State} {r.FaultMessage}");
        Console.WriteLine($"Output {(char)('A' + r.Device.Channel)} of {r.Device.Outputs}   {r.Device.Evidence}");
        Console.WriteLine(r.Device.VerificationGuide);
        Console.WriteLine("1–5 toggle traces   Q closes monitor only   Each trace scales independently");
        foreach (var (index, line) in lines.Index())
        {
            string label = $"{index + 1}  {line.Label,-14}";
            if (hidden.Contains(index)) { Console.WriteLine(label + " hidden"); continue; }
            var values = history.Select(line.Value).ToArray();
            int low = values.Min() ?? 0, high = values.Max() ?? 0;
            string trace = new(values.Select(v => v is int n ?
                "▁▂▃▄▅▆▇█"[7 * (n - low) / Math.Max(1, high - low)] : ' ').ToArray());
            Console.WriteLine($"{label}{values[^1]?.ToString() ?? "—",6}  {trace}");
        }
        Console.WriteLine("Raw balance mV   " + string.Join("  ", r.RunningCellsMv ?? r.CellsMv));
        Console.WriteLine($"Resistance mΩ   {r.ResistanceMilliohms?.ToString() ?? "—"}");
        return true;
    }
}
