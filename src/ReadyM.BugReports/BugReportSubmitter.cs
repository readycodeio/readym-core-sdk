using System.Net.Http.Headers;
using Microsoft.Extensions.Logging;

namespace ReadyM.BugReports;

/// <summary>Uploads a report as one multipart POST.</summary>
/// <remarks>Any thread: a game runs <see cref="SubmitAsync"/> off its game thread and reads the result on its own.</remarks>
public sealed class BugReportSubmitter
{
    private readonly BugReportSettings _settings;
    private readonly HttpClient _http;
    private readonly ILogger _logger;

    public BugReportSubmitter(BugReportSettings settings, HttpClient http, ILogger logger)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>Sends the report, or leaves it in the outbox when no endpoint is configured.</summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellation"/> was cancelled.</exception>
    public async Task<BugReportSubmitResult> SubmitAsync(BugReportBundle bundle, CancellationToken cancellation)
    {
        if (bundle is null) throw new ArgumentNullException(nameof(bundle));

        var endpoint = _settings.Endpoint;
        if (endpoint is null)
        {
            _logger.LogInformation("Bug report {Id} saved to {Directory}: no endpoint is configured.", bundle.Id, bundle.Directory);
            return new BugReportSubmitResult(BugReportSubmitOutcome.SavedLocally, null, bundle.Directory);
        }

        HttpResponseMessage response;
        using (var form = Form(bundle))
        using (var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = form })
        {
            if (_settings.BearerToken is { } token)
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            try
            {
                response = await _http.SendAsync(request, cancellation).ConfigureAwait(false);
            }
            catch (HttpRequestException exception)
            {
                _logger.LogWarning(exception, "Bug report {Id} could not reach {Endpoint}; it stays in {Directory}.",
                                   bundle.Id, endpoint, bundle.Directory);
                return new BugReportSubmitResult(BugReportSubmitOutcome.Unreachable, null, bundle.Directory);
            }
            catch (TaskCanceledException exception) when (!cancellation.IsCancellationRequested)
            {
                _logger.LogWarning(exception, "Bug report {Id} timed out reaching {Endpoint}; it stays in {Directory}.",
                                   bundle.Id, endpoint, bundle.Directory);
                return new BugReportSubmitResult(BugReportSubmitOutcome.Unreachable, null, bundle.Directory);
            }
        }

        using (response)
        {
            var status = (int)response.StatusCode;
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Bug report {Id} was refused by {Endpoint} with HTTP {Status}; it stays in {Directory}.",
                                   bundle.Id, endpoint, status, bundle.Directory);
                return new BugReportSubmitResult(BugReportSubmitOutcome.Rejected, status, bundle.Directory);
            }

            _logger.LogInformation("Bug report {Id} sent to {Endpoint} (HTTP {Status}).", bundle.Id, endpoint, status);
            Directory.Delete(bundle.Directory, recursive: true);
            return new BugReportSubmitResult(BugReportSubmitOutcome.Sent, status, bundle.Directory);
        }
    }

    private static MultipartFormDataContent Form(BugReportBundle bundle)
    {
        var form = new MultipartFormDataContent();
        form.Add(File(bundle.ReportPath, "application/json"), "report");

        if (bundle.ScreenshotPath is { } screenshot)
            form.Add(File(screenshot, "image/png"), "screenshot", Path.GetFileName(screenshot));

        if (bundle.LogsPath is { } logs)
            form.Add(File(logs, "application/zip"), "logs", Path.GetFileName(logs));

        return form;
    }

    private static ByteArrayContent File(string path, string mediaType)
    {
        var content = new ByteArrayContent(System.IO.File.ReadAllBytes(path));
        content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        return content;
    }
}
