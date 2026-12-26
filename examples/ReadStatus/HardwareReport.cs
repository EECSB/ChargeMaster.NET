using ChargeMaster;
using System.Runtime.InteropServices;

internal static class HardwareReport
{
    // Match whole reports so a changed command, channel, payload or padding fails closed.
    internal sealed class QueriesOnly(IReportTransport inner, int channel = 0) : IReportTransport
    {
        public byte[] Exchange(byte[] report)
        {
            if (report.Length != 65 || report[3] is not (0x57 or 0x55 or 0x5a or 0x5f) ||
                !report.AsSpan(0, 8).SequenceEqual(new byte[] { 0, 15, 3, report[3], report[4], (byte)(report[3] + report[4]), 255, 255 }) ||
                (report[4] != 1 << channel && !(channel == 0 && report[4] == 0)) ||
                report.AsSpan(8).ContainsAnyExcept((byte)0))
                throw new InvalidOperationException("Hardware reports allow only single-channel read queries.");
            return inner.Exchange(report);
        }
    }

    internal static int Run(IReportTransport transport, TextWriter output, int channel = 0)
    {
        var charger = new Charger(new QueriesOnly(transport, channel), channel: channel);
        output.WriteLine("# Read-only charger check");
        output.WriteLine();
        output.WriteLine($"- UTC date — {DateTime.UtcNow:yyyy-MM-dd}");
        output.WriteLine($"- Architecture — {RuntimeInformation.ProcessArchitecture}");
        output.WriteLine("- Evidence source and outcome — [fill in]");
        output.WriteLine("- Linux distribution and SDK — [fill in]");
        output.WriteLine("- Probe exit code — [fill in]");
        output.WriteLine($"- Output — {(char)('A' + channel)}");
        output.WriteLine("- Physical model from label — [fill in]");
        output.WriteLine("- Tested Git revision — [fill in]");
        output.WriteLine("- Simulator test result — [fill in]");
        output.WriteLine("- Operator comparison with the display — [fill in]");
        output.WriteLine("- Untested — battery programs, controls, settings changes, reset and firmware updates");
        output.WriteLine();
        output.WriteLine("## Observations");
        output.WriteLine();
        string stage = "Identity (57)";
        try
        {
            var device = charger.Identify();
            output.WriteLine($"- {stage} — {device.Model}, firmware {device.Firmware}, hardware {device.HardwareRevision}");
            if (device.Model == "100084")
                output.WriteLine("- Shared core — verify B6 Mini versus Accucel-6 from the label.");
            stage = "Activity (55)";
            var activity = charger.ReadActivity();
            if (activity.Device != device) throw new IOException();
            output.WriteLine($"- {stage} — {activity.State}");
            if (activity.State != "Idle")
            {
                output.WriteLine("- Checks stopped because the charger did not report idle.");
                return 3;
            }
            stage = "Measurements (5A and 55)";
            var reading = charger.Read();
            if (reading.Device != device || reading.State != "Idle") throw new IOException();
            output.WriteLine($"- {stage} — main {reading.PackMv} mV, raw channels in mV [{string.Join(", ", reading.CellsMv)}]");
            if (reading.PackMv >= 100 || reading.CellsMv.Any(v => v >= 500))
            {
                output.WriteLine("- Checks stopped because the inputs do not look disconnected.");
                return 3;
            }
            if (device.Model == "100084" || device.Addressed)
            {
                stage = "Program status (5F)";
                var status = reading.ProgramStatus ?? charger.ReadProgramStatus();
                if (status.Device != device) throw new IOException();
                output.WriteLine($"- {stage} — mode {status.RawMode}, reported charge {status.ReportedChargeMa} mA, discharge {status.ReportedDischargeMa} mA");
            }
            else output.WriteLine("- Program status (5F) — skipped on this core");
            output.WriteLine("- Read queries completed. Physical label and display comparison still require operator review.");
            return 0;
        }
        catch (IOException)
        {
            // Do not embed exception text, paths or raw reports in a public contribution.
            output.WriteLine($"- {stage} — incomplete. Check connection, report format, identity and idle state.");
            return 3;
        }
    }
}
