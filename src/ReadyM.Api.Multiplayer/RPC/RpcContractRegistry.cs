using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Extensions.Logging;
using ReadyM.Api.Multiplayer.Protocol.Enums;

namespace ReadyM.Api.Multiplayer.RPC;

/// <summary>
/// Every RPC and networked event contract set a host's mods declare, and the offset each set's codes start at. The host
/// registers the sets, then Seal hands out the codes in the order the server and every client number them in: by kind,
/// then by Id, ordinal.
/// <para>Threading: registered and sealed on the thread that initializes the host; nothing changes after Seal.</para>
/// </summary>
internal sealed class RpcContractRegistry(ILogger logger)
{
    private const string ServerRpcManifest = "ServerRpcManifest";
    private const string NetworkedEventManifest = "NetworkedEventManifest";
    private const string CodeSuffix = "Code";

    // Every manifest found, so a set has one entry per load context it was loaded into
    private readonly List<(RpcContractKind Kind, string Id, ushort CodeCount, Type Manifest)> _manifests = [];

    // Filled by Seal
    private readonly Dictionary<(RpcContractKind Kind, string Id), ushort> _offsets = [];

    private bool _sealed;

    /// <summary>The sets one assembly's types declare that go through the server: its server RPCs and its networked events.</summary>
    public void RegisterServerDirected(IEnumerable<Type> types)
    {
        var all = types.ToList();
        Register(all, RpcContractKind.ServerRpc, ServerRpcManifest, "TotalEventCount");
        Register(all, RpcContractKind.NetworkedEvent, NetworkedEventManifest, "TotalEventCount");
    }

    /// <summary>The set one assembly's types declare that clients send each other. Only a client numbers these.</summary>
    public void RegisterBetweenClients(IEnumerable<Type> types)
        => Register(types, RpcContractKind.BetweenClientsRpc, ServerRpcManifest, "TotalClientEventCount");

    /// <summary>Adds each problem: a set declared twice, and every set together over the code space.</summary>
    public void Check(List<string> problems)
    {
        var sets = Sets().ToList();

        foreach (var set in sets)
            foreach (var copy in set.Skip(1))
                problems.Add($"{set.Key.Kind} set {set.Key.Id} is declared twice, in {set.First().Manifest.Assembly.Location} and {copy.Manifest.Assembly.Location}.");

        var codes = sets.Sum(set => set.First().CodeCount);
        if (codes > RpcOffsetProvider.Capacity)
            problems.Add($"The RPC contract sets need {codes} codes, and the custom code space holds {RpcOffsetProvider.Capacity}.");
    }

    /// <summary>
    /// Hands each set its codes. A set loaded into several load contexts is one set with one slice, so its copies agree on
    /// which code a contract is.
    /// </summary>
    public void Seal(RpcOffsetProvider offsets)
    {
        ThrowIfSealed();
        _sealed = true;

        foreach (var set in Sets().OrderBy(set => set.Key.Kind).ThenBy(set => set.Key.Id, StringComparer.Ordinal))
        {
            var (kind, id) = set.Key;
            var count = set.First().CodeCount;

            foreach (var copy in set.Where(copy => copy.CodeCount != count))
                logger.LogError(
                    "Contract set {Id} is loaded in two sizes, {First} codes and {Other}, so the copies were built from different sources and cannot share one set of codes.",
                    id, count, copy.CodeCount);

            var offset = offsets.GetNextOffset(count, RoutingOf(kind));
            _offsets.Add(set.Key, offset);
            logger.LogInformation("Assigned offset {Offset} ({Count} codes) to {Kind} set {Id}, in {Copies} load context(s)", offset, count, kind, id, set.Count());
        }
    }

    /// <summary>What a set's own codes are moved by on the wire.</summary>
    /// <exception cref="InvalidOperationException">No code is handed out yet, or no loaded mod declares the set.</exception>
    public ushort GetOffset(RpcContractKind kind, string id)
    {
        if (!_sealed)
            throw new InvalidOperationException($"{kind} set {id} has no codes yet: the RPC contract registry is not sealed.");

        return _offsets.TryGetValue((kind, id), out var offset)
            ? offset
            : throw new InvalidOperationException($"{kind} set {id} has no codes: no registered assembly declares it.");
    }

    /// <summary>Each code that goes through the server, with its RPC's or networked event's name.</summary>
    public List<(RelayMessageCode Code, string Name)> ReadMessageNames()
    {
        if (!_sealed)
            throw new InvalidOperationException("The RPC contract registry is not sealed yet: no code is handed out before Seal.");

        var messageNames = new List<(RelayMessageCode Code, string Name)>();

        foreach (var (kind, id) in _offsets.Keys.Where(set => RoutingOf(set.Kind) == MessageRouting.ToServer).OrderBy(set => _offsets[set]))
        {
            var (_, _, count, manifest) = _manifests.First(entry => entry.Kind == kind && entry.Id == id);

            if (TryReadMessageNames(manifest, id, count, _offsets[(kind, id)], out var names))
                messageNames.AddRange(names);
            else
                logger.LogError(
                    "{Manifest} set {Id} does not declare its {Count} codes in order - possible generator version mismatch. "
                    + "Its messages are not named in the metrics.", manifest.Name, id, count);
        }

        return messageNames;
    }

    /// <summary>
    /// Names the wire codes a manifest declares, as <c>{Name}Code</c> constants of <c>MinAnyCustomEvent</c> plus their
    /// index. A server RPC manifest declares its between-clients codes after its server-directed ones, so only the
    /// first <paramref name="count"/> are read.
    /// </summary>
    /// <returns>False if the constants are not numbered 0 to <paramref name="count"/> - 1 in declaration order.</returns>
    internal static bool TryReadMessageNames(
        Type manifest, string id, ushort count, ushort offset, out List<(RelayMessageCode Code, string Name)> names)
    {
        names = manifest.GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(RelayMessageCode) && field.Name.EndsWith(CodeSuffix, StringComparison.Ordinal))
            .OrderBy(field => field.MetadataToken)
            .Take(count)
            .Select(field => ((RelayMessageCode)field.GetValue(null)! + offset, $"{field.Name.Substring(0, field.Name.Length - CodeSuffix.Length)} ({id})"))
            .ToList();

        for (var index = 0; index < names.Count; index++)
            if (names[index].Code != RelayMessageCode.MinAnyCustomEvent + offset + (ushort)index)
                return false;

        return names.Count == count;
    }

    private void Register(IEnumerable<Type> types, RpcContractKind kind, string manifestName, string countName)
    {
        ThrowIfSealed();

        if (types.FirstOrDefault(type => type.Name == manifestName && type is { IsAbstract: true, IsSealed: true }) is not { } manifest)
            return;

        if (manifest.GetField("Id")?.GetValue(null) is not string id || manifest.GetField(countName)?.GetValue(null) is not ushort count)
        {
            logger.LogError("Assembly {Assembly} has {Manifest} but is missing expected members - possible generator version mismatch.", manifest.Assembly.GetName().Name, manifestName);
            return;
        }

        _manifests.Add((kind, id, count, manifest));
    }

    private IEnumerable<IGrouping<(RpcContractKind Kind, string Id), (RpcContractKind Kind, string Id, ushort CodeCount, Type Manifest)>> Sets()
        => _manifests.GroupBy(manifest => (manifest.Kind, manifest.Id));

    private static MessageRouting RoutingOf(RpcContractKind kind) => kind switch
    {
        RpcContractKind.ServerRpc => MessageRouting.ToServer,
        RpcContractKind.NetworkedEvent => MessageRouting.ToServer,
        RpcContractKind.BetweenClientsRpc => MessageRouting.BetweenClients,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unhandled RPC contract kind."),
    };

    private void ThrowIfSealed()
    {
        if (_sealed)
            throw new InvalidOperationException("The RPC contract registry is sealed: the codes are handed out, so no set registers any more.");
    }
}

/// <summary>What a set's messages are, in the order the codes are handed out.</summary>
internal enum RpcContractKind
{
    ServerRpc,
    NetworkedEvent,

    /// <summary>Last, since the server does not number these.</summary>
    BetweenClientsRpc,
}
