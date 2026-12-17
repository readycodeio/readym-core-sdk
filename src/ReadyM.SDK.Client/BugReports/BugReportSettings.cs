namespace ReadyM.SDK.Client.BugReports;

/// <summary>What a game's SDK supplies for sending reports. A mod supplies none of it.</summary>
public sealed class BugReportSettings
{
    /// <param name="apiBaseUrl">The ReadyM API the launcher named, or null when it named none.</param>
    /// <param name="bearerToken">The launcher's token for that API, or null.</param>
    /// <param name="logFiles">The log files whose tails go with every report.</param>
    /// <param name="minimumInterval">How long after a report the next one is refused. Zero turns that off.</param>
    /// <exception cref="ArgumentException">The API address is not an absolute http or https URL.</exception>
    public BugReportSettings(string? apiBaseUrl, string? bearerToken, IReadOnlyList<string> logFiles,
                             long maxLogBytesPerFile, TimeSpan minimumInterval)
    {
        if (maxLogBytesPerFile < 1)
            throw new ArgumentOutOfRangeException(nameof(maxLogBytesPerFile), maxLogBytesPerFile, "Must be at least one byte.");
        if (minimumInterval < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(minimumInterval), minimumInterval, "Must not be negative.");

        ApiBaseUrl = ParseApi(apiBaseUrl);
        BearerToken = string.IsNullOrWhiteSpace(bearerToken) ? null : bearerToken;
        LogFiles = logFiles ?? throw new ArgumentNullException(nameof(logFiles));
        MaxLogBytesPerFile = maxLogBytesPerFile;
        MinimumInterval = minimumInterval;
    }

    public Uri? ApiBaseUrl { get; }
    public string? BearerToken { get; }
    public IReadOnlyList<string> LogFiles { get; }
    public long MaxLogBytesPerFile { get; }
    public TimeSpan MinimumInterval { get; }

    private static Uri? ParseApi(string? apiBaseUrl)
    {
        if (string.IsNullOrWhiteSpace(apiBaseUrl)) return null;
        if (!Uri.TryCreate(apiBaseUrl, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new ArgumentException($"The API address '{apiBaseUrl}' is not an absolute http or https URL.", nameof(apiBaseUrl));
        return uri;
    }
}
