using System.Net;

namespace ReadyM.BugReports.Tests;

/// <summary>Answers every request with one status, or throws, and keeps what it was sent.</summary>
internal sealed class RecordingHttpHandler : HttpMessageHandler
{
    private readonly HttpStatusCode _status;
    private readonly Exception? _throw;

    public RecordingHttpHandler(HttpStatusCode status) => _status = status;

    private RecordingHttpHandler(Exception toThrow) => _throw = toThrow;

    public static RecordingHttpHandler Throwing(Exception toThrow) => new(toThrow);

    public List<RecordedRequest> Requests { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (_throw is not null) throw _throw;

        var parts = new List<RecordedPart>();
        if (request.Content is MultipartFormDataContent form)
        {
            foreach (var part in form)
            {
                var disposition = part.Headers.ContentDisposition!;
                parts.Add(new RecordedPart(
                    disposition.Name!.Trim('"'),
                    disposition.FileName?.Trim('"'),
                    part.Headers.ContentType?.MediaType,
                    await part.ReadAsByteArrayAsync(cancellation)));
            }
        }

        Requests.Add(new RecordedRequest(
            request.Method,
            request.RequestUri!.ToString(),
            request.Headers.Authorization?.ToString(),
            request.Content?.Headers.ContentType?.MediaType,
            parts));

        return new HttpResponseMessage(_status);
    }
}

internal sealed record RecordedRequest(
    HttpMethod Method, string Uri, string? Authorization, string? ContentType, List<RecordedPart> Parts);

internal sealed record RecordedPart(string Name, string? FileName, string? ContentType, byte[] Body);
