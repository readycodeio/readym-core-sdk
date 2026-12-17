using Microsoft.Extensions.Logging;

namespace ReadyM.SDK.Client.BugReports.Logs;

/// <summary>Reads the end of a log file that the game may still be writing.</summary>
internal sealed class LogTailReader(ILogger logger)
{
    /// <summary>The last <paramref name="maxBytes"/> bytes of the file, or null when it cannot be read.</summary>
    public byte[]? ReadTail(string path, long maxBytes)
    {
        if (maxBytes < 1) throw new ArgumentOutOfRangeException(nameof(maxBytes), maxBytes, "Must be at least one byte.");

        try
        {
            // Shared for writing and deletion: the game keeps its logs open and rotates them.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

            var length = stream.Length;
            var count = (int)Math.Min(length, maxBytes);
            stream.Seek(length - count, SeekOrigin.Begin);

            var tail = new byte[count];
            var read = 0;
            while (read < count)
            {
                var got = stream.Read(tail, read, count - read);
                if (got == 0) break;
                read += got;
            }

            return read == count ? tail : tail.Take(read).ToArray();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Bug report: the log file {Path} could not be read, so it is left out.", path);
            return null;
        }
    }
}
