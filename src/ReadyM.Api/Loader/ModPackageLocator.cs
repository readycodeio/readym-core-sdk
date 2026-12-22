using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace ReadyM.Api.Loader;

/// <summary>
/// Reads the mods' manifests and orders them, for the relay's two halves, the dev deploy and the client: Order, the one
/// function that orders, where the order is computed; Follow, which executes the relay's order, on the client. It logs
/// what it drops; its callers log the order.
/// </summary>
internal sealed class ModPackageLocator(ILogger logger)
{
    /// <summary>The relay: its mods folder's mods, ordered with its stated order.</summary>
    public IReadOnlyList<ModPackage> Locate(string modsDirectory, IReadOnlyList<string> loadOrder)
    {
        if (!Directory.Exists(modsDirectory))
        {
            logger.LogError("Mods directory '{ModsDirectory}' not found", modsDirectory);
            return [];
        }

        return Locate(Directory.GetDirectories(modsDirectory).OrderBy(d => d, StringComparer.Ordinal), loadOrder);
    }

    /// <summary>
    /// Any mod folders, each with its manifest.json: a mods folder's, or the declared mods' (ClientManifests.Write); an
    /// unreadable manifest is logged and skipped.
    /// </summary>
    public IReadOnlyList<ModPackage> Locate(IEnumerable<string> modDirectories, IReadOnlyList<string> loadOrder)
        => Order(Read(modDirectories, skipUnreadable: true), loadOrder, placed: []);

    /// <summary>The client: its mods folder's mods, in the relay's order.</summary>
    public IReadOnlyList<ModPackage> Follow(string modsDirectory)
    {
        if (!Directory.Exists(modsDirectory))
        {
            logger.LogError("Mods directory '{ModsDirectory}' not found", modsDirectory);
            return [];
        }

        return Follow(Read(Directory.GetDirectories(modsDirectory).OrderBy(d => d, StringComparer.Ordinal), skipUnreadable: false));
    }

    /// <summary>
    /// The relay's order as each manifest's loadOrder states it, never re-checked, reordered or dropped; then the mods the
    /// relay does not know, by Order. A set it cannot follow throws, so no mod loads.
    /// </summary>
    internal IReadOnlyList<ModPackage> Follow(IReadOnlyList<ModPackage> packages)
    {
        if (packages.FirstOrDefault(p => string.IsNullOrWhiteSpace(p.Manifest.UniqueId)) is { } blank)
            throw new InvalidOperationException($"The mod in {blank.Directory} has no uniqueId: the client cannot follow the relay's order");
        if (packages.GroupBy(p => p.Manifest.UniqueId, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1) is { } repeated)
            throw new InvalidOperationException($"Two mods have the uniqueId {repeated.Key}: the client cannot follow the relay's order");
        if (packages.Where(p => p.Manifest.LoadOrder is not null).GroupBy(p => p.Manifest.LoadOrder).FirstOrDefault(g => g.Count() > 1) is { } shared)
            throw new InvalidOperationException($"Two mods have the loadOrder {shared.Key}: the client cannot follow the relay's order");

        var placed = packages.Where(p => p.Manifest.LoadOrder is not null).OrderBy(p => p.Manifest.LoadOrder).ToList();
        return [.. placed, .. Order(packages.Except(placed).ToList(), loadOrder: [], placed)];
    }

    /// <summary>
    /// The one function that orders: every rule that ignores, overrides or drops a mod is here. placed: mods already in
    /// the order whose presence meets a dependency (the client's relay-ordered mods); the relay passes none.
    /// </summary>
    internal IReadOnlyList<ModPackage> Order(IReadOnlyList<ModPackage> packages, IReadOnlyList<string> loadOrder, IReadOnlyList<ModPackage> placed)
    {
        foreach (var package in packages.Where(p => p.Manifest.LoadOrder is not null))
            logger.LogError("Mod {Id} states a loadOrder, which only the relay writes: ignored", package.Manifest.UniqueId);

        // A blank id, or an id an earlier folder (ordinal) has: that mod is dropped
        var kept = new List<ModPackage>();
        var seen = new Dictionary<string, ModPackage>(StringComparer.Ordinal);
        foreach (var package in packages.OrderBy(p => p.Directory, StringComparer.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(package.Manifest.UniqueId))
            {
                logger.LogError("Mod '{Directory}' has no uniqueId in its {FileName}. Skipping", package.Directory, ModManifest.FileName);
                continue;
            }

            if (seen.TryGetValue(package.Manifest.UniqueId, out var existing))
            {
                logger.LogError("Mod '{Directory}' declares id {Id}, already used by '{Other}'. Skipping",
                    package.Directory, package.Manifest.UniqueId, existing.Directory);
                continue;
            }

            if (package.SdkMajor is not (1 or 2))
            {
                logger.LogError("Mod {Id} states sdkMajor {Major}, which this version does not know. Skipping",
                    package.Manifest.UniqueId, package.SdkMajor);
                continue;
            }

            seen[package.Manifest.UniqueId] = package;
            kept.Add(package);
        }

        // Before byId, so nothing resolves against a dropped mod
        DropAcrossMajors(kept, seen);

        var byId = kept.Concat(placed).ToDictionary(p => p.Manifest.UniqueId, StringComparer.Ordinal);
        foreach (var unknown in loadOrder.Where(id => !seen.ContainsKey(id)))
            logger.LogWarning("The relay's Mods:LoadOrder lists {Id}, which no mod has: skipped", unknown);

        return Sort(kept, byId, loadOrder.Where(seen.ContainsKey).Distinct(StringComparer.Ordinal).ToList());
    }

    /// <summary>
    /// Drops each mod that depends on a mod of the other SDK major, logged per mod: the two majors never interoperate. The
    /// dependency is looked up among every accepted mod, so it is found whatever was dropped before it.
    /// </summary>
    private void DropAcrossMajors(List<ModPackage> kept, Dictionary<string, ModPackage> seen)
    {
        kept.RemoveAll(package =>
        {
            foreach (var dependency in package.Manifest.Dependencies)
            {
                if (!seen.TryGetValue(dependency.UniqueId, out var target) || target.SdkMajor == package.SdkMajor)
                    continue;

                // An SDK 2.0 mod may depend on a mod of the SDK before that bridges its shapes to SDK 2.0 mods, by
                // shipping v1-schema.json: the dependency is what shows it those shapes. Nothing else crosses
                if (package.SdkMajor == 2 && target.SdkMajor == 1 && File.Exists(Path.Combine(target.ServerDirectory, "v1-schema.json")))
                    continue;

                logger.LogError("Mod {Id} is sdkMajor {Major} and depends on {Dependency}, which is sdkMajor {DependencyMajor}: " +
                                "mods of different SDK majors cannot depend on each other. Skipping",
                    package.Manifest.UniqueId, package.SdkMajor, target.Manifest.UniqueId, target.SdkMajor);
                return true;
            }

            return false;
        });
    }

    /// <summary>
    /// Each folder's manifest.json, in the given order; a folder without one is skipped, with a debug log. An unreadable
    /// manifest is logged and skipped where the order is computed, and throws on the client.
    /// </summary>
    private List<ModPackage> Read(IEnumerable<string> modDirectories, bool skipUnreadable)
    {
        var packages = new List<ModPackage>();
        foreach (var directory in modDirectories)
        {
            var path = Path.Combine(directory, ModManifest.FileName);
            if (!File.Exists(path))
            {
                logger.LogDebug("'{Directory}' has no {FileName}, not a mod package", directory, ModManifest.FileName);
                continue;
            }

            ModManifest? manifest;
            Exception? failure = null;
            try
            {
                manifest = JsonSerializer.Deserialize(File.ReadAllText(path), ModManifestSerializerContext.Default.ModManifest);
            }
            catch (Exception e)
            {
                manifest = null;
                failure = e;
            }

            if (manifest is not null)
            {
                packages.Add(new ModPackage(directory, manifest));
                continue;
            }

            if (!skipUnreadable)
                throw new InvalidOperationException($"The {ModManifest.FileName} in '{directory}' cannot be read: the client cannot follow the relay's order", failure);

            logger.LogError(failure, "Failed to read {FileName} in '{Directory}'. Skipping", ModManifest.FileName, directory);
        }

        return packages;
    }

    /// <summary>
    /// Kahn: a mod is ready once every dependency is placed, and the mod stated before it is placed; the smallest ready id
    /// (ordinal) goes next. Stuck with a stated mod left, the stated order wins.
    /// </summary>
    private List<ModPackage> Sort(List<ModPackage> packages, Dictionary<string, ModPackage> byId, IReadOnlyList<string> stated)
    {
        // A missing dependency, one too old, or one dropped: that mod is dropped, logged, until nothing changes
        var dropped = DropUnmet(packages, byId);
        var left = packages.Where(p => !dropped.Contains(p)).ToList();
        var leftIds = new HashSet<string>(left.Select(p => p.Manifest.UniqueId), StringComparer.Ordinal);

        // Each stated mod still in the sort waits for the one stated before it, as for one more dependency
        var statedLeft = stated.Where(leftIds.Contains).ToList();
        var after = statedLeft.Skip(1).Zip(statedLeft, (later, earlier) => (later, earlier)).ToDictionary(pair => pair.later, pair => pair.earlier, StringComparer.Ordinal);

        // What each mod still waits for: its dependencies in the sort, the mods already placed counting as met
        var waitsOn = left.ToDictionary(p => p.Manifest.UniqueId,
            p => new HashSet<string>(p.Manifest.Dependencies.Select(d => d.UniqueId).Where(leftIds.Contains), StringComparer.Ordinal), StringComparer.Ordinal);
        var waiting = waitsOn.ToDictionary(w => w.Key, w => w.Value.Count + (after.ContainsKey(w.Key) ? 1 : 0), StringComparer.Ordinal);

        var ready = new SortedSet<string>(waiting.Where(w => w.Value == 0).Select(w => w.Key), StringComparer.Ordinal);
        var sorted = new List<ModPackage>();
        var sortedIds = new HashSet<string>(StringComparer.Ordinal);
        while (true)
        {
            while (ready.Min is { } id)
            {
                ready.Remove(id);
                sorted.Add(byId[id]);
                sortedIds.Add(id);
                foreach (var next in DependentsOf(id, waitsOn).Concat(after.Where(a => a.Value == id).Select(a => a.Key)))
                    if (--waiting[next] == 0 && !sortedIds.Contains(next))
                        ready.Add(next);
            }

            // Stuck with a stated mod left, the stated order contradicts a dependency: the earliest one goes next anyway
            var stuck = statedLeft.FirstOrDefault(statedId => !sortedIds.Contains(statedId));
            if (stuck is null)
                break;

            logger.LogError("The relay's Mods:LoadOrder places {Id} before a mod it depends on: loaded in the stated order anyway", stuck);
            waiting[stuck] = 0;
            ready.Add(stuck);
        }

        // What never became ready is in or behind a dependency cycle with no stated mod in it: each logged and dropped
        LogCycles(waiting.Keys.Where(id => !sortedIds.Contains(id)));
        return sorted;
    }

    /// <summary>Drops each mod with a missing, too old or dropped dependency, logged, until nothing changes.</summary>
    private HashSet<ModPackage> DropUnmet(List<ModPackage> packages, Dictionary<string, ModPackage> byId)
    {
        var dropped = new HashSet<ModPackage>();
        bool changed;
        do
        {
            changed = false;
            foreach (var package in packages.Where(p => !dropped.Contains(p)))
            {
                var id = package.Manifest.UniqueId;
                foreach (var dependency in package.Manifest.Dependencies)
                {
                    if (!byId.TryGetValue(dependency.UniqueId, out var dependencyPackage))
                        logger.LogError("Mod '{Id}' depends on '{DependencyId}', which is not installed. Skipping", id, dependency.UniqueId);
                    else if (!IsVersionSatisfied(dependencyPackage.Manifest.Version, dependency.MinimumVersion))
                        logger.LogError("Mod '{Id}' needs '{DependencyId}' {MinimumVersion} or newer, found {FoundVersion}. Skipping",
                            id, dependency.UniqueId, dependency.MinimumVersion, dependencyPackage.Manifest.Version);
                    else if (dropped.Contains(dependencyPackage))
                        logger.LogError("Mod '{Id}' is skipped because its dependency '{DependencyId}' could not be loaded", id, dependency.UniqueId);
                    else
                        continue;

                    dropped.Add(package);
                    changed = true;
                    break;
                }
            }
        } while (changed);

        return dropped;
    }

    /// <summary>The mods still in the sort that wait on the given one.</summary>
    private static IEnumerable<string> DependentsOf(string id, Dictionary<string, HashSet<string>> waitsOn)
        => waitsOn.Where(w => w.Value.Contains(id)).Select(w => w.Key);

    /// <summary>Logs each mod a dependency cycle holds back, which is dropped.</summary>
    private void LogCycles(IEnumerable<string> ids)
    {
        foreach (var id in ids.OrderBy(id => id, StringComparer.Ordinal))
            logger.LogError("Circular mod dependency involving '{Id}'. Skipping", id);
    }

    private static bool IsVersionSatisfied(string available, string minimum)
    {
        if (string.IsNullOrWhiteSpace(minimum))
            return true;

        if (Version.TryParse(available, out var availableVersion) && Version.TryParse(minimum, out var minimumVersion))
            return availableVersion >= minimumVersion;

        return string.Compare(available, minimum, StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
