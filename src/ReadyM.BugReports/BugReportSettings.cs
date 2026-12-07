namespace ReadyM.BugReports;

/// <summary>Where reports go and what they carry, as a game configures it.</summary>
public sealed class BugReportSettings
{
    /// <param name="endpoint">An absolute http(s) URL, or null or blank for none: reports then stay in the outbox.</param>
    /// <param name="bearerToken">Sent as a bearer token with every report, when given.</param>
    /// <param name="outboxDirectory">Where a report's files are written before they are sent.</param>
    /// <param name="logFiles">The log files a report with logs takes the tail of.</param>
    /// <param name="maxLogBytesPerFile">How much of the end of each log file is taken.</param>
    public BugReportSettings(string? endpoint, string? bearerToken, string outboxDirectory,
                             IReadOnlyList<string> logFiles, long maxLogBytesPerFile)
    {
        if (string.IsNullOrWhiteSpace(outboxDirectory))
            throw new ArgumentException("A bug report needs an outbox directory.", nameof(outboxDirectory));
        if (maxLogBytesPerFile < 1)
            throw new ArgumentOutOfRangeException(nameof(maxLogBytesPerFile), maxLogBytesPerFile, "Must be at least one byte.");

        Endpoint = ParseEndpoint(endpoint);
        BearerToken = string.IsNullOrWhiteSpace(bearerToken) ? null : bearerToken;
        OutboxDirectory = outboxDirectory;
        LogFiles = logFiles ?? throw new ArgumentNullException(nameof(logFiles));
        MaxLogBytesPerFile = maxLogBytesPerFile;
    }

    /// <summary>Where reports are posted; null while no endpoint is configured.</summary>
    public Uri? Endpoint { get; }

    public string? BearerToken { get; }

    public string OutboxDirectory { get; }

    public IReadOnlyList<string> LogFiles { get; }

    public long MaxLogBytesPerFile { get; }

    private static Uri? ParseEndpoint(string? endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint)) return null;

        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new ArgumentException($"The bug report endpoint '{endpoint}' is not an absolute http or https URL.", nameof(endpoint));

        return uri;
    }
}
