using System.Collections.Generic;

namespace ReadyM.Api.Loader;

internal class ModManifest
{
    public const string FileName = "manifest.json";

    public class ModDependency
    {
        public string UniqueId { get; set; } = null!;

        public string MinimumVersion { get; set; } = null!;
    }

    public string UniqueId { get; set; } = null!;

    public string Name { get; set; } = null!;

    public string Version { get; set; } = null!;

    public string Author { get; set; } = null!;

    public string? Link { get; set; }

    public string? Description { get; set; }

    public List<ModDependency> Dependencies { get; set; } = [];

    // The mod's place in the relay's order, written only by the relay and the dev deploy into the copy a client gets; a
    // mod without one is ordered by its dependencies, after every mod with one. The relay ignores an authored one.
    public int? LoadOrder { get; set; }

    // The SDK major version the mod is built against; missing means 1
    public int? SdkMajor { get; set; }

    // Overrides the default Lua entry paths; the languages themselves are detected from the files
    public ModLuaEntries? Lua { get; set; }

    public class ModLuaEntries
    {
        public string? Client { get; set; }

        public string? Server { get; set; }
    }
}
