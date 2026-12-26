using System.Runtime.CompilerServices;

namespace ChargeMaster;

public enum Change { Connected, Sample, Started, Stopped, Finished, Fault, Recovered }

public sealed record Observation(DateTimeOffset Timestamp, Change Change, Reading Reading);

public static class Monitoring
{
    /// <summary>Poll sequentially until cancelled. An I/O error terminates the stream without retrying commands.</summary>
    public static async IAsyncEnumerable<Observation> WatchAsync(this Charger charger, TimeSpan? interval = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var period = interval ?? TimeSpan.FromSeconds(1);
        if (period < TimeSpan.FromMilliseconds(100)) throw new ArgumentOutOfRangeException(nameof(interval));
        Reading? last = null;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var now = charger.Read();
            if (last != null && now.Device != last.Device) throw new IOException("Monitored charger changed.");
            var change = (last?.State, now.State) switch
            {
                (_, "Fault") when last?.FaultCode != now.FaultCode => Change.Fault,
                (null, _) => Change.Connected,
                (var before, var after) when before == after => Change.Sample,
                (_, "Finished") => Change.Finished,
                (_, "Running") => Change.Started,
                ("Running", "Idle") => Change.Stopped,
                ("Fault", "Idle") => Change.Recovered,
                _ => Change.Sample
            };
            yield return new Observation(DateTimeOffset.UtcNow, change, now);
            last = now;
            await Task.Delay(period, cancellationToken).ConfigureAwait(false);
        }
    }
}
