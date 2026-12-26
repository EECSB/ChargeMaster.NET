# ChargeMaster.NET

[GitHub source](https://github.com/EECSB/ChargeMaster.NET) · [API and examples](https://github.com/EECSB/ChargeMaster.NET#api-and-units) · [Hardware verification](https://github.com/EECSB/ChargeMaster.NET/blob/main/AGENTS.md) · [Report an issue](https://github.com/EECSB/ChargeMaster.NET/issues/new?template=hardware.yml)

Read charger telemetry, review battery programs and control compatible ChargeMaster USB HID devices from C# on .NET 10. The built-in transport uses Linux hidraw and works on Raspberry Pi. The library has no third-party runtime dependencies.

## Install

```sh
dotnet add package ChargeMaster.NET
```

## Read a charger

Use the USB port path of your charger in place of `1-2.3`.

```csharp
using ChargeMaster;

using var hid = new LinuxHid("1-2.3");
var charger = new Charger(hid);
var reading = charger.Read();
Console.WriteLine($"{reading.State}, {reading.PackMv / 1000.0:F3} V");
```

The first output is selected by default. For output B on a multi-channel device use `new Charger(hid, channel: 1)`. The [command-line examples](https://github.com/EECSB/ChargeMaster.NET/tree/main/examples) include port discovery, live graphs, hardware reports and interactive program review.

## Hardware coverage

Physical idle reads were tested on a Turnigy Accucel-6. SkyRC B6, D, Q and Neo families, Voltcraft and the other [catalog profiles](https://github.com/EECSB/ChargeMaster.NET/blob/main/src/ChargeMaster/Models.cs) have simulation coverage only. Charging under load is unverified. Confirm the model, output, pack chemistry and limits before using controls. Owners can [contribute a read-only hardware report](https://github.com/EECSB/ChargeMaster.NET/blob/main/AGENTS.md).

[0BSD license](https://github.com/EECSB/ChargeMaster.NET/blob/main/LICENSE) · [Third-party notices](https://github.com/EECSB/ChargeMaster.NET/blob/main/THIRD-PARTY-NOTICES.txt)
