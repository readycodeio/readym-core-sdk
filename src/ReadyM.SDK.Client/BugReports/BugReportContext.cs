namespace ReadyM.SDK.Client.BugReports;

/// <summary>What the game knows about where a report comes from.</summary>
public sealed class BugReportContext
{
    public BugReportContext(string game, string modVersion, string? playerId, string? server)
    {
        Game = game ?? throw new ArgumentNullException(nameof(game));
        ModVersion = modVersion ?? throw new ArgumentNullException(nameof(modVersion));
        PlayerId = playerId;
        Server = server;
    }

    /// <summary>A stable id for the game, such as <c>oblivion-remastered</c>.</summary>
    public string Game { get; }

    public string ModVersion { get; }

    /// <summary>The player's account id, when the game knows it.</summary>
    public string? PlayerId { get; }

    /// <summary>The server the player is on, when connected.</summary>
    public string? Server { get; }
}
