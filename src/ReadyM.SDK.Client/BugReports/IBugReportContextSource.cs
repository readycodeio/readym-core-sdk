namespace ReadyM.SDK.Client.BugReports;

/// <summary>What a report says about where it was made, from the game's SDK.</summary>
/// <remarks>Asked as a report is sent, so one made after connecting names the server.</remarks>
public interface IBugReportContextSource
{
    BugReportContext Current();
}
