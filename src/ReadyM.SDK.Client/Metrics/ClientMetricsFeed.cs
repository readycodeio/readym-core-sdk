using System.Text.Json;
using System.Text.Json.Serialization;

namespace ReadyM.SDK.Client.Metrics;

/// <summary>
/// The client's metrics as a display wants them: the kept history at once, then each sample as it closes, as
/// JSON. It knows nothing of what draws them, so a web page, a console or a file can each be the display.
/// </summary>
/// <remarks>
/// GAME THREAD. Open only while something is looking: a closed feed serializes nothing, and with no other
/// subscriber the metrics stop working out which systems the time went to.
/// </remarks>
internal sealed class ClientMetricsFeed(IClientMetrics metrics)
{
    private IDisposable? _subscription;

    public bool IsOpen => _subscription is not null;

    /// <summary>
    /// Starts delivering to <paramref name="display"/>: first the history, as a JSON array of samples with
    /// <see cref="ClientMetricsBatch.History"/>, then each new sample as an array of one with
    /// <see cref="ClientMetricsBatch.Live"/>. Opening an open feed moves it to the new display.
    /// </summary>
    public void Open(Action<string, ClientMetricsBatch> display)
    {
        Close();
        display(Json(metrics.History()), ClientMetricsBatch.History);
        _subscription = metrics.Subscribe(sample => display(Json([sample]), ClientMetricsBatch.Live));
    }

    public void Close()
    {
        _subscription?.Dispose();
        _subscription = null;
    }

    private static string Json(ClientMetricsSample[] samples)
        => JsonSerializer.Serialize(samples, ClientMetricsJson.Default.ClientMetricsSampleArray);
}

internal enum ClientMetricsBatch
{
    /// <summary>Everything kept so far, oldest first. Replaces whatever the display held.</summary>
    History = 0,

    /// <summary>The newest sample, to add to what the display holds.</summary>
    Live = 1,
}

[JsonSerializable(typeof(ClientMetricsSample[]))]
internal sealed partial class ClientMetricsJson : JsonSerializerContext;
