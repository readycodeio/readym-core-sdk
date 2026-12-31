using ReadyM.SDK.Events;

namespace ReadyM.SDK.Server.Events;

/// <summary>The former name of <see cref="IServerGameEvents"/>.</summary>
[Obsolete("Use IServerGameEvents.")]
public interface IServerNetworkedEvents : IServerGameEvents, INetworkedEvents;
