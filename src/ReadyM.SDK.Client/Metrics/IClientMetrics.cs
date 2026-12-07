namespace ReadyM.SDK.Client.Metrics;

/// <summary>
/// The client's own performance, one sample a second: frames, the ECS update, the round trip to the server and the
/// mods' runtime. Collected whether or not anybody listens, so a subscriber starts with the last minute.
/// </summary>
/// <remarks>GAME THREAD. Samples are delivered on it, between two frames.</remarks>
internal interface IClientMetrics
{
    /// <summary>The kept samples, oldest first.</summary>
    ClientMetricsSample[] History();

    /// <summary>
    /// Hears every sample from the next one on, until disposed. While anybody subscribes, each sample also says
    /// which systems and services the time went to.
    /// </summary>
    IDisposable Subscribe(Action<ClientMetricsSample> onSample);
}
