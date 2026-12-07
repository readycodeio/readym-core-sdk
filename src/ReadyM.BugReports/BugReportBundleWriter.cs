using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using ReadyM.BugReports.Logs;

namespace ReadyM.BugReports;

/// <summary>Writes a report's files into the outbox, where they wait to be sent.</summary>
public sealed class BugReportBundleWriter
{
    private const string ReportFile = "report.json";
    private const string ScreenshotFile = "screenshot.png";
    private const string LogsFile = "logs.zip";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private readonly BugReportSettings _settings;
    private readonly TimeProvider _clock;
    private readonly ILogger _logger;
    private readonly LogTailReader _logs;

    public BugReportBundleWriter(BugReportSettings settings, TimeProvider clock, ILogger logger)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _logs = new LogTailReader(logger);
    }

    /// <summary>
    /// Writes one report, with the PNG at <paramref name="screenshotPath"/> (null when none was taken) when the draft
    /// asks for it. A log file that cannot be read is left out, with a warning.
    /// </summary>
    /// <exception cref="ArgumentException">The draft does not pass its own check.</exception>
    public BugReportBundle Write(BugReportDraft draft, BugReportContext context, string? screenshotPath)
    {
        if (draft is null) throw new ArgumentNullException(nameof(draft));
        if (context is null) throw new ArgumentNullException(nameof(context));

        var check = draft.Check();
        if (check != BugReportDraftCheck.Valid)
            throw new ArgumentException($"A bug report draft that is not valid cannot be written ({check}).", nameof(draft));

        var now = _clock.GetUtcNow();
        var id = Guid.NewGuid().ToString("N");
        var directory = Path.Combine(_settings.OutboxDirectory,
                                     now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + id);
        Directory.CreateDirectory(directory);

        string? screenshot = null;
        if (draft.AttachScreenshot && screenshotPath is not null)
        {
            screenshot = Path.Combine(directory, ScreenshotFile);
            File.Copy(screenshotPath, screenshot);
        }

        var logNames = new List<string>();
        string? logs = null;
        if (draft.AttachLogs)
            logs = WriteLogs(Path.Combine(directory, LogsFile), logNames);

        var document = new BugReportDocument
        {
            Id = id,
            CreatedAt = now.ToString("o", CultureInfo.InvariantCulture),
            Game = context.Game,
            ModVersion = context.ModVersion,
            PlayerId = context.PlayerId,
            Server = context.Server,
            Details = draft.Details,
            BlocksProgression = draft.BlocksProgression,
            HasScreenshot = screenshot is not null,
            Logs = logNames,
        };

        var report = Path.Combine(directory, ReportFile);
        File.WriteAllText(report, JsonSerializer.Serialize(document, Json));

        return new BugReportBundle(id, directory, report, screenshot, logs);
    }

    /// <returns>The zip's path, or null when no log could be read and no zip was written.</returns>
    private string? WriteLogs(string zipPath, List<string> names)
    {
        var tails = new List<(string Name, byte[] Bytes)>();
        foreach (var path in _settings.LogFiles)
        {
            var tail = _logs.ReadTail(path, _settings.MaxLogBytesPerFile);
            if (tail is null) continue;

            tails.Add((UniqueName(Path.GetFileName(path), tails.Count + 1, names), tail));
        }

        if (tails.Count == 0) return null;

        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            foreach (var (name, bytes) in tails)
            {
                using var entry = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
                entry.Write(bytes, 0, bytes.Length);
            }
        }

        return zipPath;
    }

    private static string UniqueName(string name, int position, List<string> taken)
    {
        var unique = taken.Contains(name) ? position + "-" + name : name;
        taken.Add(unique);
        return unique;
    }
}
