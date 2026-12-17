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
}
