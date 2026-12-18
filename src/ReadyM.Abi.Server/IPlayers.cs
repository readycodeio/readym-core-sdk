using ReadyM.Abi;

namespace ReadyM.Abi.Server;

/// <summary>The players connected to the relay. A player is their relay id, a small integer while they are connected.</summary>
[SdkExport]
public interface IPlayers
{
    /// <summary>How many players are connected.</summary>
    int Count();

    /// <summary>Disconnects the player; they cannot reconnect until they restart the game.</summary>
    void Kick(uint player);

    /// <summary>The player's ReadyM account id, the same on every server and across restarts, or empty if unknown.</summary>
    string GetReadyMId(uint player);

    /// <summary>
    /// Calls the handler with each player who connects from now on, during a later server tick, until Off is given the
    /// subscription id this returns or the mod is unloaded.
    /// </summary>
    int OnJoined(Action<uint> handler);

    /// <summary>As OnJoined, for each player who disconnects.</summary>
    int OnLeft(Action<uint> handler);

    /// <summary>Ends one of this mod's subscriptions; the handler is released and never called again.</summary>
    void Off(int subscription);
}
