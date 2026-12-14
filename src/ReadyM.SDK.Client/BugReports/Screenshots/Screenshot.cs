namespace ReadyM.SDK.Client.BugReports.Screenshots;

/// <summary>A captured image, PNG-encoded.</summary>
public sealed class Screenshot
{
    internal Screenshot(int width, int height, byte[] png)
    {
        Width = width;
        Height = height;
        Png = png;
    }

    public int Width { get; }

    public int Height { get; }

    public byte[] Png { get; }

    /// <summary>Writes the PNG to <paramref name="path"/>, creating its directory and replacing any file there.</summary>
    public void Save(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        File.WriteAllBytes(path, Png);
    }
}
