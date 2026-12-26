using System.Text.Json;
using ChargeMaster;

int channel = 0;
if (args is ["--channel", [>= 'A' and <= 'D'], ..])
{
    channel = args[1][0] - 'A';
    args = args[2..];
}
if (args is not [_, "stop"] and not [_, "review", _] and not [_, "start", _])
{
    Console.Error.WriteLine("Usage: Control [--channel A-D] <USB port> stop | review <profile.json> | start <profile.json>");
    return 2;
}

var json = new JsonSerializerOptions { WriteIndented = true, PropertyNameCaseInsensitive = true };
try
{
    using var hid = new LinuxHid(args[0]);
    var charger = new Charger(hid, channel: channel);
    if (args[1] == "stop")
    {
        Console.WriteLine(JsonSerializer.Serialize(charger.Stop(), json));
        return 0;
    }
    var profile = JsonSerializer.Deserialize<ProgramProfile>(File.ReadAllText(args[2]), json)
        ?? throw new JsonException("Missing program.");
    var review = charger.Review(profile);
    Console.WriteLine($"Output {(char)('A' + channel)}. {review.Reading.Device.Evidence}");
    Console.WriteLine(review.Reading.Device.VerificationGuide);
    Console.WriteLine(JsonSerializer.Serialize(review, json));
    if (args[1] == "review") return 0;
    if (Console.IsInputRedirected) throw new InvalidOperationException("Interactive confirmation required.");
    Console.WriteLine("Verify pack, chemistry, wiring, current, cutoffs and cell count at the charger. Stay present.");
    Console.WriteLine("Type START within 30 seconds to run this program. Exiting does not stop the charger.");
    if (Console.ReadLine() != "START") return 2;
    Console.WriteLine(JsonSerializer.Serialize(charger.Start(review), json));
    return 0;
}
catch (Exception e) when (e is IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException or JsonException)
{
    Console.Error.WriteLine(e.Message);
    Console.Error.WriteLine("Check the physical display. Do not retry an uncertain start.");
    return 1;
}
