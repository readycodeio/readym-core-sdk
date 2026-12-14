using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using ReadyM.SDK.Client.BugReports.Logs;
using ReadyM.SDK.Client.BugReports.Screenshots;

namespace ReadyM.SDK.Client.BugReports;

/// <summary>
/// <see cref="IBugReports"/> for any game: checks a report, adds the logs and the context, asks the ReadyM API where
/// reports go, and posts it there. Everything is held in memory and nothing is written to disk.
/// </summary>
public sealed class BugReportSender : IBugReports
{
    private const string UploadUrlPath = "api/bug-reports/upload-url";

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly BugReportSettings _settings;
    private readonly IBugReportContextSource _context;
    private readonly HttpClient _http;
    private readonly TimeProvider _clock;
    private readonly ILogger _logger;
    private readonly LogTailReader _logs;
    private readonly WindowScreenshotCapture _capture;

    private readonly object _intervalLock = new();
    private DateTimeOffset? _lastAttempt;   // guarded by _intervalLock

    public BugReportSender(BugReportSettings settings, IBugReportContextSource context, HttpClient http,
                           TimeProvider clock, ILogger logger)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _logs = new LogTailReader(logger);
        _capture = new WindowScreenshotCapture(logger);
    }

    public async Task<BugReportSendResult> SendBugReport(string title, string? description, BugReportKind kind,
                                                         byte[]? screenshot, CancellationToken cancellation = default)
    {
        var draft = new BugReportDraft(title, description, kind, screenshot);
        switch (draft.Check())
        {
            case BugReportDraftCheck.TitleMissing: return BugReportSendResult.TitleMissing;
            case BugReportDraftCheck.TitleTooLong: return BugReportSendResult.TitleTooLong;
            case BugReportDraftCheck.DescriptionTooLong: return BugReportSendResult.DescriptionTooLong;
            case BugReportDraftCheck.ScreenshotNotAPng: return BugReportSendResult.ScreenshotNotAPng;
            case BugReportDraftCheck.ScreenshotTooLarge: return BugReportSendResult.ScreenshotTooLarge;
        }

        if (_settings.ApiBaseUrl is not { } api || _settings.BearerToken is not { } token)
        {
            _logger.LogInformation("Bug report not sent: the game was not handed an API address and a token.");
            return BugReportSendResult.NotConfigured;
        }

        if (!TakeTurn()) return BugReportSendResult.TooSoon;

        try
        {
            if (await AskWhereToSend(api, token, cancellation).ConfigureAwait(false) is not { } uploadUrl)
                return BugReportSendResult.Rejected;

            // Off the caller's thread: the log files are read here.
            var logs = await Task.Run(ReadLogs, cancellation).ConfigureAwait(false);

            using var form = Form(draft, _context.Current(), logs);
            using var response = await Send(HttpMethod.Post, uploadUrl, token, form, cancellation).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Bug report refused by {Url} with HTTP {Status}; it is dropped.", WithoutQuery(uploadUrl), (int)response.StatusCode);
                return BugReportSendResult.Rejected;
            }

            _logger.LogInformation("Bug report sent to {Url} (HTTP {Status}).", WithoutQuery(uploadUrl), (int)response.StatusCode);
            return BugReportSendResult.Sent;
        }
        catch (HttpRequestException exception)
        {
            _logger.LogWarning(exception, "Bug report could not reach the server; it is dropped.");
            return BugReportSendResult.Unreachable;
        }
        catch (TaskCanceledException exception) when (!cancellation.IsCancellationRequested)
        {
            _logger.LogWarning(exception, "Bug report timed out reaching the server; it is dropped.");
            return BugReportSendResult.Unreachable;
        }
    }

    public Task<byte[]?> CaptureScreenshot(CancellationToken cancellation = default)
        => Task.Run(() => _capture.TryCapture(out var shot) == ScreenshotCaptureResult.Captured ? shot!.Png : null, cancellation);

    // The address without its ticket, for the log: the log is one of the files a report carries.
    private static string WithoutQuery(Uri url) => url.GetLeftPart(UriPartial.Path);

    // True when enough time has passed since the last report that got this far, which then becomes this one.
    private bool TakeTurn()
    {
        var now = _clock.GetUtcNow();
        lock (_intervalLock)
        {
            if (_lastAttempt is { } last && now - last < _settings.MinimumInterval) return false;
            _lastAttempt = now;
            return true;
        }
    }

    /// <returns>Where to post the report, or null when the API did not name an http(s) address.</returns>
    private async Task<Uri?> AskWhereToSend(Uri api, string token, CancellationToken cancellation)
    {
        var ask = new Uri(api.AbsoluteUri.TrimEnd('/') + "/" + UploadUrlPath);
        using var response = await Send(HttpMethod.Get, ask, token, null, cancellation).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("Bug report: {Url} answered HTTP {Status}, so the report is dropped.", ask, (int)response.StatusCode);
            return null;
        }

        var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        try
        {
            using var answer = JsonDocument.Parse(body);
            if (answer.RootElement.ValueKind == JsonValueKind.Object
                && answer.RootElement.TryGetProperty("url", out var url) && url.ValueKind == JsonValueKind.String
                && Uri.TryCreate(url.GetString(), UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                return uri;
        }
        catch (JsonException)
        {
            // Falls through to the warning: an answer that is not JSON names no address either.
        }

        _logger.LogWarning("Bug report: {Url} did not name an http(s) address to send to, so the report is dropped.", ask);
        return null;
    }

    private async Task<HttpResponseMessage> Send(HttpMethod method, Uri url, string token, HttpContent? content,
                                                 CancellationToken cancellation)
    {
        using var request = new HttpRequestMessage(method, url) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _http.SendAsync(request, cancellation).ConfigureAwait(false);
    }

    /// <returns>Each readable log's tail under a line with its name, or null when none could be read.</returns>
    private byte[]? ReadLogs()
    {
        using var text = new MemoryStream();
        foreach (var path in _settings.LogFiles)
        {
            if (_logs.ReadTail(path, _settings.MaxLogBytesPerFile) is not { } tail) continue;

            var header = Encoding.UTF8.GetBytes("===== " + Path.GetFileName(path) + " =====\n");
            text.Write(header, 0, header.Length);
            text.Write(tail, 0, tail.Length);
            if (tail.Length == 0 || tail[tail.Length - 1] != (byte)'\n') text.WriteByte((byte)'\n');
        }

        return text.Length == 0 ? null : text.ToArray();
    }

    private MultipartFormDataContent Form(BugReportDraft draft, BugReportContext context, byte[]? logs)
    {
        var document = new BugReportDocument
        {
            Title = draft.Title,
            Description = draft.Description,
            BlocksProgression = draft.Kind == BugReportKind.BlocksProgress,
            Exploitable = draft.Kind == BugReportKind.Exploit,
            Game = context.Game,
            ModVersion = context.ModVersion,
            PlayerId = context.PlayerId,
            Server = context.Server,
            CreatedAt = _clock.GetUtcNow().ToString("o", CultureInfo.InvariantCulture),
        };

        var form = new MultipartFormDataContent();
        form.Add(Part(JsonSerializer.SerializeToUtf8Bytes(document, Json), "application/json"), "report");
        if (draft.Screenshot is { } screenshot) form.Add(Part(screenshot, "image/png"), "screenshot", "screenshot.png");
        if (logs is not null) form.Add(Part(logs, "text/plain"), "logs", "logs.txt");
        return form;
    }

    private static ByteArrayContent Part(byte[] bytes, string mediaType)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        return content;
    }
}
