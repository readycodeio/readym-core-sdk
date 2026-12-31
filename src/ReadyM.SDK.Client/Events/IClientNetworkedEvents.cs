using ReadyM.SDK.Events;

namespace ReadyM.SDK.Client.Events;

/// <summary>The former name of <see cref="IClientGameEvents"/>.</summary>
[Obsolete("Use IClientGameEvents.")]
public interface IClientNetworkedEvents : IClientGameEvents, INetworkedEvents;
