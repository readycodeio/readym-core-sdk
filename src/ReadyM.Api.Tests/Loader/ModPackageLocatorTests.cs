using Microsoft.Extensions.Logging;
using ReadyM.Api.Loader;
using ReadyM.Api.Tests.Async;

namespace ReadyM.Api.Tests.Loader;

// The one order and the client's following of it, over manifests and stated orders the tests pass as data: deterministic,
// a bad mod drops only itself and its dependents, the stated order, a stated order that contradicts a dependency winning,
// and a client that follows the relay's order unchecked or fails as a whole.
public sealed class ModPackageLocatorTests
{
    private readonly CapturingLogger _log = new();

    private static ModPackage Mod(string folder, string id, int? loadOrder = null, params string[] dependsOn) => new(
        folder,
        new ModManifest
        {
            UniqueId = id, Name = id, Version = "1.0.0", Author = "test", LoadOrder = loadOrder,
            Dependencies = [.. dependsOn.Select(d => new ModManifest.ModDependency { UniqueId = d, MinimumVersion = "" })]
        });

    private static string[] Ids(IEnumerable<ModPackage> packages) => [.. packages.Select(p => p.Manifest.UniqueId)];

    private IEnumerable<string> Errors => _log.Entries.Where(e => e.Level >= LogLevel.Error).Select(e => e.Message);

    [Fact]
    public void Mods_with_no_dependency_between_them_are_ordered_by_id_whatever_the_folder_names()
    {
        var packages = new[] { Mod("a", "c"), Mod("b", "a"), Mod("c", "b") };

        var order = new ModPackageLocator(new FailOnErrorLogger()).Order(packages, loadOrder: [], placed: []);

        Assert.Equal(["a", "b", "c"], Ids(order));
    }

    [Fact]
    public void A_missing_dependency_drops_that_mod_and_its_dependents_only()
    {
        var packages = new[]
        {
            Mod("1", "base"), Mod("2", "needs-missing", null, "missing"), Mod("3", "behind", null, "needs-missing"), Mod("4", "fine", null, "base")
        };

        var order = new ModPackageLocator(_log).Order(packages, loadOrder: [], placed: []);

        Assert.Equal(["base", "fine"], Ids(order));
        Assert.Contains(Errors, m => m.Contains("needs-missing") && m.Contains("not installed"));
        Assert.Contains(Errors, m => m.Contains("behind") && m.Contains("could not be loaded"));
    }

    [Fact]
    public void A_cycle_drops_the_mods_in_it_and_behind_it_only()
    {
        var packages = new[]
        {
            Mod("1", "x", null, "y"), Mod("2", "y", null, "x"), Mod("3", "behind", null, "x"), Mod("4", "free")
        };

        var order = new ModPackageLocator(_log).Order(packages, loadOrder: [], placed: []);

        Assert.Equal(["free"], Ids(order));
        Assert.Equal(3, Errors.Count(m => m.Contains("Circular")));
    }

    [Fact]
    public void The_stated_order_keeps_the_listed_mods_in_its_order_and_places_the_rest_by_their_dependencies()
    {
        var packages = new[] { Mod("1", "a"), Mod("2", "b"), Mod("3", "c"), Mod("4", "d", null, "c") };

        var order = new ModPackageLocator(new FailOnErrorLogger()).Order(packages, loadOrder: ["c", "a"], placed: []);

        Assert.Equal(["b", "c", "a", "d"], Ids(order));
    }

    [Fact]
    public void A_stated_order_contradicting_a_dependency_wins_and_is_logged_as_an_error()
    {
        var packages = new[] { Mod("1", "a", null, "b"), Mod("2", "b") };

        var order = new ModPackageLocator(_log).Order(packages, loadOrder: ["a", "b"], placed: []);

        Assert.Equal(["a", "b"], Ids(order));
        Assert.Contains(Errors, m => m.Contains("Mods:LoadOrder places a before a mod it depends on"));
    }

    [Fact]
    public void A_stated_id_no_mod_has_is_one_warning_and_skipped()
    {
        var order = new ModPackageLocator(_log).Order([Mod("1", "a")], loadOrder: ["nope", "a"], placed: []);

        Assert.Equal(["a"], Ids(order));
        Assert.Contains("nope", Assert.Single(_log.Entries, e => e.Level == LogLevel.Warning).Message);
        Assert.Empty(Errors);
    }

    [Fact]
    public void A_mod_with_a_blank_uniqueId_is_dropped()
    {
        var order = new ModPackageLocator(_log).Order([Mod("1", " "), Mod("2", "a")], loadOrder: [], placed: []);

        Assert.Equal(["a"], Ids(order));
        Assert.Contains(Errors, m => m.Contains("'1' has no uniqueId"));
    }

    [Fact]
    public void A_repeated_uniqueId_drops_the_later_folder_by_ordinal_path()
    {
        var order = new ModPackageLocator(_log).Order([Mod("b", "a"), Mod("B", "a")], loadOrder: [], placed: []);

        Assert.Equal("B", Assert.Single(order).Directory);
        Assert.Contains(Errors, m => m.Contains("'b' declares id a, already used by 'B'"));
    }

    [Fact]
    public void A_dependency_below_its_minimum_version_drops_the_mod()
    {
        var needsNew = new ModPackage("2", new ModManifest
        {
            UniqueId = "needs-new", Name = "needs-new", Version = "1.0.0", Author = "test",
            Dependencies = [new ModManifest.ModDependency { UniqueId = "base", MinimumVersion = "2.0.0" }]
        });

        var order = new ModPackageLocator(_log).Order([Mod("1", "base"), needsNew], loadOrder: [], placed: []);

        Assert.Equal(["base"], Ids(order));
        Assert.Contains(Errors, m => m.Contains("'needs-new' needs 'base' 2.0.0 or newer, found 1.0.0"));
    }

    [Fact]
    public void The_relay_ignores_an_authored_loadOrder()
    {
        var packages = new[] { Mod("1", "a", loadOrder: 5), Mod("2", "b", loadOrder: 0) };

        var order = new ModPackageLocator(_log).Order(packages, loadOrder: [], placed: []);

        Assert.Equal(["a", "b"], Ids(order));
        Assert.Equal(2, Errors.Count(m => m.Contains("only the relay writes")));
    }

    [Fact]
    public void The_client_follows_the_relays_loadOrder_without_checking_dependencies()
    {
        // b depends on a mod the client lacks and on one placed after it: the relay ordered it, so it stays
        var packages = new[] { Mod("1", "a", 2), Mod("2", "b", 0, "a", "server-only"), Mod("3", "c", 1) };

        var order = new ModPackageLocator(new FailOnErrorLogger()).Follow(packages);

        Assert.Equal(["b", "c", "a"], Ids(order));
    }

    [Fact]
    public void The_client_places_the_mods_the_relay_does_not_know_after_its_order_by_their_dependencies()
    {
        var packages = new[] { Mod("1", "z-relay", 0), Mod("2", "own-b", null, "own-c"), Mod("3", "own-c", null, "z-relay"), Mod("4", "a-relay", 1) };

        var order = new ModPackageLocator(new FailOnErrorLogger()).Follow(packages);

        Assert.Equal(["z-relay", "a-relay", "own-c", "own-b"], Ids(order));
    }

    [Fact]
    public void The_client_fails_as_a_whole_on_two_mods_with_one_loadOrder()
    {
        var packages = new[] { Mod("1", "a", 0), Mod("2", "b", 0) };

        Assert.Throws<InvalidOperationException>(() => new ModPackageLocator(new FailOnErrorLogger()).Follow(packages));
    }

    [Fact]
    public void The_client_fails_as_a_whole_on_a_mod_with_a_blank_uniqueId()
    {
        var packages = new[] { Mod("1", "a", 0), Mod("2", " ", 1) };

        Assert.Throws<InvalidOperationException>(() => new ModPackageLocator(new FailOnErrorLogger()).Follow(packages));
    }

    [Fact]
    public void The_client_fails_as_a_whole_on_two_mods_with_one_uniqueId()
    {
        var packages = new[] { Mod("1", "a", 0), Mod("2", "a", 1) };

        Assert.Throws<InvalidOperationException>(() => new ModPackageLocator(new FailOnErrorLogger()).Follow(packages));
    }

    private static ModPackage ModOfMajor(int? sdkMajor, string folder, string id, params string[] dependsOn) => new(
        folder,
        new ModManifest
        {
            UniqueId = id, Name = id, Version = "1.0.0", Author = "test", SdkMajor = sdkMajor,
            Dependencies = [.. dependsOn.Select(d => new ModManifest.ModDependency { UniqueId = d, MinimumVersion = "" })]
        });

    [Fact]
    public void A_manifest_without_sdkMajor_is_major_1_and_its_lua_entry_is_server_main_lua()
    {
        var mod = Mod("folder", "a");

        Assert.Null(mod.Manifest.SdkMajor);
        Assert.Equal(1, mod.SdkMajor);
        Assert.Equal(Path.Combine("folder", "server/main.lua"), mod.LuaServerEntry);
    }

    [Fact]
    public void The_manifest_reader_takes_sdkMajor_and_the_lua_entry()
    {
        var mods = Path.Combine(AppContext.BaseDirectory, "ModPackageLocatorTests-" + Guid.NewGuid().ToString("N"));
        var dir = Path.Combine(mods, "v2");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, ModManifest.FileName),
            """{ "uniqueId": "v2", "name": "v2", "version": "1.0.0", "author": "test", "sdkMajor": 2, "lua": { "server": "server/entry.lua" } }""");
        try
        {
            var mod = Assert.Single(new ModPackageLocator(new FailOnErrorLogger()).Locate(mods, loadOrder: []));

            Assert.Equal(2, mod.SdkMajor);
            Assert.Equal("server/entry.lua", mod.Manifest.Lua?.Server);
            Assert.Null(mod.Manifest.Lua?.Client);
            Assert.Equal(Path.Combine(dir, "server/entry.lua"), mod.LuaServerEntry);
        }
        finally
        {
            Directory.Delete(mods, recursive: true);
        }
    }

    [Fact]
    public void Mods_of_both_majors_share_one_order()
    {
        var packages = new[] { ModOfMajor(2, "1", "b"), ModOfMajor(null, "2", "c"), ModOfMajor(1, "3", "a"), ModOfMajor(2, "4", "d", "b") };

        var order = new ModPackageLocator(new FailOnErrorLogger()).Order(packages, loadOrder: ["c"], placed: []);

        Assert.Equal(["a", "b", "c", "d"], Ids(order));
    }

    [Fact]
    public void An_unknown_sdkMajor_drops_that_mod_and_its_dependents_only()
    {
        var packages = new[] { ModOfMajor(3, "1", "future"), ModOfMajor(1, "2", "behind", "future"), ModOfMajor(1, "3", "fine") };

        var order = new ModPackageLocator(_log).Order(packages, loadOrder: [], placed: []);

        Assert.Equal(["fine"], Ids(order));
        Assert.Contains(Errors, m => m == "Mod future states sdkMajor 3, which this version does not know. Skipping");
        Assert.Contains(Errors, m => m.Contains("behind") && m.Contains("not installed"));
        Assert.Equal(2, Errors.Count());
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public void A_dependency_across_majors_drops_the_dependent_and_what_depends_on_it(int baseMajor, int otherMajor)
    {
        var packages = new[]
        {
            ModOfMajor(baseMajor, "1", "base"), ModOfMajor(otherMajor, "2", "cross", "base"),
            ModOfMajor(otherMajor, "3", "behind", "cross"), ModOfMajor(otherMajor, "4", "fine")
        };

        var order = new ModPackageLocator(_log).Order(packages, loadOrder: [], placed: []);

        Assert.Equal(["base", "fine"], Ids(order));
        Assert.Contains(Errors, m => m ==
            $"Mod cross is sdkMajor {otherMajor} and depends on base, which is sdkMajor {baseMajor}: mods of different SDK majors cannot depend on each other. Skipping");
        Assert.Contains(Errors, m => m.Contains("behind"));
        Assert.Equal(2, Errors.Count());
    }

    [Fact]
    public void An_sdk_2_mod_may_depend_on_an_sdk_1_mod_that_bridges_its_shapes()
    {
        var mods = Path.Combine(AppContext.BaseDirectory, "ModPackageLocatorTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(mods, "bridge", ModPackage.ServerFolder));
        File.WriteAllText(Path.Combine(mods, "bridge", ModPackage.ServerFolder, "v1-schema.json"), "{}");
        try
        {
            var packages = new[]
            {
                ModOfMajor(1, Path.Combine(mods, "bridge"), "bridge"), ModOfMajor(2, "2", "reader", "bridge"),
                ModOfMajor(1, "3", "backwards", "reader")
            };

            var order = new ModPackageLocator(_log).Order(packages, loadOrder: [], placed: []);

            // The 2.0 mod reads the bridge; nothing crosses the other way
            Assert.Equal(["bridge", "reader"], Ids(order));
            Assert.Single(Errors);
        }
        finally
        {
            Directory.Delete(mods, recursive: true);
        }
    }

    [Fact]
    public void The_client_fails_as_a_whole_on_an_unreadable_manifest()
    {
        var mods = Path.Combine(AppContext.BaseDirectory, "ModPackageLocatorTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(mods, "mod"));
        File.WriteAllText(Path.Combine(mods, "mod", ModManifest.FileName), "{ not json");
        try
        {
            Assert.Throws<InvalidOperationException>(() => new ModPackageLocator(new FailOnErrorLogger()).Follow(mods));
        }
        finally
        {
            Directory.Delete(mods, recursive: true);
        }
    }
}
