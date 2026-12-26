# ChargeMaster.NET

[![NuGet](https://img.shields.io/nuget/v/ChargeMaster.NET.svg?label=nuget)](https://www.nuget.org/packages/ChargeMaster.NET)
[![Tests](https://github.com/EECSB/ChargeMaster.NET/actions/workflows/test.yml/badge.svg)](https://github.com/EECSB/ChargeMaster.NET/actions/workflows/test.yml)
[![License](https://img.shields.io/badge/license-0BSD-blue.svg)](LICENSE)

A dependency-free .NET 10 driver for single and multi-channel ChargeMaster USB chargers. It communicates directly over USB HID. The included transport uses Linux hidraw. The protocol and simulated tests run without USB hardware.

> **Hardware testers wanted.** All SkyRC and Voltcraft profiles have only been tested in simulation with this driver. We welcome reports from owners, including failures. Only the Turnigy Accucel-6 has had physical reads tested here. Charging under load remains unverified.

## Help verify a charger

Use the [read-only verification guide](https://github.com/EECSB/ChargeMaster.NET/blob/main/AGENTS.md) on Linux with the battery disconnected and the charger idle. You can [submit an issue](https://github.com/EECSB/ChargeMaster.NET/issues/new?template=hardware.yml) or contribute a [hardware report](https://github.com/EECSB/ChargeMaster.NET/tree/main/hardware-reports) by pull request. The verification command is in the GitHub checkout.

**Copy this prompt into your coding agent**

> Clone https://github.com/EECSB/ChargeMaster.NET and follow AGENTS.md. Run the simulator tests first. Confirm the physical model and USB port with me, then run only the read-only verification check with the battery disconnected. Compare the results with my observations. Show me the sanitized report. After I approve it, push only the report to a branch on my fork and open a pull request against EECSB/ChargeMaster.NET. Return the PR link. Do not start or stop a battery program or change any settings.

## Compatibility

| Label | USB core | Balance inputs | Charge / discharge current ceiling | Evidence |
| --- | --- | --- | --- | --- |
| Turnigy Accucel-6 80 W | 100084 | 6 | 10 A / 2 A with explicit variant | Live reads and simulated programs |
| SkyRC B6 Mini | 100084 | 6 | 6 A / 2 A | Simulation only |
| SkyRC B6AC V2 | 100008 | 6 | 6 A / 2 A | Simulation only |
| Voltcraft Ultimate 1000 W | 100069 | 8 | 40 A / 8 A | Simulation only |

The default for code 100084 is the common 6 A ceiling. Only select `new Charger(hid, ChargerVariant.Accucel6_80W)` after checking the physical label. A supplied variant must match the returned core. These are command bounds. Actual limits also depend on power, supply, pack and cooling. The Voltcraft profile uses ordinary discharge only. The driver does not configure regenerative discharge.

The extra models are experimental. A compatible HID descriptor, identity and report layout are required. The [catalog](src/ChargeMaster/Models.cs) lists 46 identifiers including D, Q, Neo and industrial units. Output counts and addressed commands are provisional. Power supplies and dischargers have no battery charge programs.

Run `dotnet run --project examples/ReadStatus -- --models` to list profiles. Use `--channel B` for the second output or pass `channel: 1` to the Charger constructor. The first output is the default. Check the physical output before any operation.

## Build and test

```sh
dotnet build ChargeMaster.slnx -c Release
dotnet run --project tests -c Release
```

The test executable exits nonzero on failure. It simulates a charger in memory and checks complete HID reports, including checksums and padding, against known examples. No charger is opened by the tests.

## Read a charger

On Linux, use the physical USB port name from sysfs, e.g. `1-2.3`. The process needs permission to open the corresponding hidraw node for both reading and writing because even status queries send an output report. Close other charger applications first.

```sh
dotnet run --project examples/ReadStatus -- 1-2.3
```

Run `dotnet run --project examples/ReadStatus -- --list` to enumerate candidate Linux ports without contacting the devices. Check the physical port before using it. Discovery does not confirm model identity.

Append one of these options to the port command.

- `--verify` prints a Markdown report for the [hardware workflow](https://github.com/EECSB/ChargeMaster.NET/blob/main/AGENTS.md). Use only with a disconnected battery and an idle charger.
- `--program` reads the optional 5F mode and current fields on core 100084. These values may differ from the product label.
- `--info` reads device identity, firmware, hardware revision and model limits.
- `--activity` reads operating state without a settings request.
- `--watch` emits JSON lines with transitions. `--csv` writes readings to standard output.
- `--chart` plots voltage, current, capacity and both temperatures over the last 60 samples. Keys 1–5 toggle traces. Q exits monitoring. Finishes and faults are reported in the terminal.

The separate `examples/Control` project takes a port followed by `review <profile.json>`, `start <profile.json>` or `stop`. The JSON fields follow ProgramProfile. Review is read-only. Start always performs a new review and requires interactive confirmation. This example uses automatic model selection.

For the [published release](https://www.nuget.org/packages/ChargeMaster.NET) use `dotnet add package ChargeMaster.NET`. For features on main, reference `src/ChargeMaster/ChargeMaster.csproj` from your application. For a local NuGet package, run `dotnet pack src/ChargeMaster -c Release`.

```csharp
using ChargeMaster;

using var hid = new LinuxHid("1-2.3");
var charger = new Charger(hid);
var reading = charger.Read();
Console.WriteLine($"{reading.State}, {reading.PackMv / 1000.0:F3} V");
```

## API and units

| Operation | Behavior |
| --- | --- |
| LinuxHid.Discover | Candidate ports from sysfs without opening the HID device |
| Identify | Model, version, capabilities and configured variant |
| ReadProgramStatus | Raw mode and reported current fields on core 100084 |
| ReadActivity | State, decoded fault or running counters, output voltage, temperatures, resistance and active balance readings |
| Read | Full report including raw pack and six or eight balance inputs, limits and activity |
| WatchAsync | Sequential cancellable observations including program start, stop, completion, recovery and faults |
| Review | Checks a ProgramProfile against fresh readings and returns a single-use review |
| Start | Consumes the review within 30 seconds, validates the pack again and sends the program |
| Stop | Confirms identity, requests stop and reads state |
| Save | Updates one setting and checks its readback |
| FactoryReset | Requires idle state, no detected battery and explicit RESET confirmation |

OutputWatts uses running output voltage and current from the same report. It is absent when the data is unavailable.

Voltage settings use mV per cell. Currents use mA. Timer and rest use minutes. The running counter uses seconds. Capacity uses mAh. Temperature uses °C. Unconnected balance inputs can report small nonzero values. Capacity and Rated on a profile are descriptive and do not program safety limits.

- LiPo, LiIon, LiFe and LiHV support Charge, Fast Charge, Storage, Discharge and multi-cell Balance.
- NiMH and NiCd support Charge, Auto Charge, Discharge, Re-Peak and Cycle.
- Pb supports Charge and Discharge.
- Settings cover cycle rest time, timer, capacity, sound and temperature on compatible B6 devices. Voltcraft settings are read-only. Input cutoff is read-only on all profiles. Factory reset is limited to the 100084 family and unavailable with the explicit B6 Mini variant.

## Hardware and safety

Live Turnigy reads were tested on Linux ARM64. The additional models have not been tested on physical chargers. Program and settings frames were tested with simulated hardware. Charging under load and factory reset have not been verified on a real battery charger with this driver. Firmware updates, keypad emulation and internal memory slots are outside the verified protocol. The USB model code alone does not establish compatibility with another charger.

Keep one owner per port. Serialize operations and bind each review to the same physical charger, USB enumeration and operator. Use the optional expected device number on Linux when reopening a port. Require a present operator to verify the battery chemistry, cell count, current, limits and wiring before starting. Voltage cannot establish chemistry or a battery's safe current. Losing the connection does not stop a program. If a command times out, check the charger display and use its physical stop control as needed. Never automatically retry a start.

## References and license

[Protocol notes](https://github.com/EECSB/ChargeMaster.NET/blob/main/PROTOCOL.md) describe the packet layout and evidence. This independent implementation uses the [chargemaster-protocol research](https://github.com/thomashenauer/chargemaster-protocol), [B6 program definitions](https://github.com/buxtronix/b6max) and reports observed from Charger Master 1.55. No vendor application or firmware is included.

Compatibility research included [Charge Guru](https://github.com/maciek134/charge-guru), [libb6](https://github.com/maciek134/libb6), [ChargeMaster for Node.js](https://github.com/alangecker/chargemaster) and [skyrc-usb](https://github.com/bokic/skyrc-usb). No GPL source is bundled.

Original work is available under [0BSD](https://github.com/EECSB/ChargeMaster.NET/blob/main/LICENSE). See [third-party notices](https://github.com/EECSB/ChargeMaster.NET/blob/main/THIRD-PARTY-NOTICES.txt) for the upstream MIT notice.

## Publishing

Set Version in src/ChargeMaster/ChargeMaster.csproj and merge the tested change to main. Push an annotated tag matching that exact version, for example `git tag -a v0.2.0 -m "ChargeMaster.NET 0.2.0"` followed by `git push origin v0.2.0`. The [release workflow](.github/workflows/publish-nuget.yml) checks the version, tests the driver, verifies the package, publishes to NuGet and attaches the package and symbols to a GitHub release. Retry using the same tag in Actions. Branch builds and pull requests only test and pack.

Maintainers configure NuGet Trusted Publishing for EECSB/ChargeMaster.NET and publish-nuget.yml with no environment, scoped to ChargeMaster.NET. The GitHub Actions secret NUGET_USER holds the NuGet profile name.
