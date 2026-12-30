using System.Xml;

namespace ReadyM.SDK.Lua.Definitions;

internal static class Program
{
    private const string Usage =
        "Usage: ReadyM.SDK.Lua.Definitions --output <sdk.d.lua> [--reference-dir <directory>] <sdk.dll> ...";

    public static int Main(string[] args)
    {
        if (args is ["--help"])
        {
            Console.WriteLine(Usage);
            return 0;
        }

        try
        {
            string? output = null;
            List<string> roots = [], directories = [];
            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--output" when i + 1 < args.Length && output == null:
                        output = Path.GetFullPath(args[++i]);
                        break;
                    case "--reference-dir" when i + 1 < args.Length:
                        directories.Add(args[++i]);
                        break;
                    default:
                        if (args[i].StartsWith('-'))
                            throw new ArgumentException(Usage);
                        roots.Add(args[i]);
                        break;
                }
            }

            if (roots.Count == 0 || output == null || !output.EndsWith(".d.lua", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException(Usage);

            var sdk = SdkMetadata.Read(roots, directories);
            var contents = new LuaDefinitions().Render(sdk);
            foreach (var warning in sdk.Warnings)
                Console.Error.WriteLine("Warning: " + warning);

            // Watchers should never see a partially written library. Unchanged input needs no notification.
            if (!File.Exists(output) || File.ReadAllText(output) != contents)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                var temp = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(temp, contents);
                    File.Move(temp, output, overwrite: true);
                }
                finally
                {
                    File.Delete(temp);
                }
            }
            Console.WriteLine($"Wrote {sdk.Types.Count} SDK names to {output}");
            return 0;
        }
        catch (Exception e) when (e is IOException or BadImageFormatException or ArgumentException or
                                      UnauthorizedAccessException or InvalidOperationException or XmlException)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }
}
