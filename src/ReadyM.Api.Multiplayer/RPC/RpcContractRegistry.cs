using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;
using ReadyM.Api.Multiplayer.Protocol.Enums;

namespace ReadyM.Api.Multiplayer.RPC;

/// <summary>
/// Every RPC and networked event contract set the loaded mods declare, and where each set's codes start. The constructor
/// runs the registrations and hands out the codes, by kind, then by Id, ordinal, so the server and every client number the
/// same sets the same way whatever order their registrations ran in.
/// <para>Threading: nothing changes after the constructor, so any thread may read it.</para>
/// </summary>
internal sealed class RpcContractRegistry : IRpcContractRegistry
{
    /// <summary>How many codes the mods can have. The rest are the engine's.</summary>
    internal const int Capacity = ushort.MaxValue - (int)RelayMessageCode.MinAnyCustomEvent;

    private readonly Dictionary<(RpcContractKind Kind, string Id), string[]> _codeNames = [];
    private readonly Dictionary<(RpcContractKind Kind, string Id), ushort> _offsets = [];
    private readonly List<(RelayMessageCode Code, string Name)> _messageNames = [];
    private readonly RelayMessageCode _betweenClientsStart;
    private readonly RelayMessageCode _betweenClientsEnd;
    private readonly ILogger _logger;
    private readonly bool _sealed;

    /// <exception cref="InvalidOperationException">The sets together need more codes than the space holds.</exception>
    public RpcContractRegistry(IEnumerable<IRpcContractRegistration> registrations, ILogger logger)
    {
        _logger = logger;

        foreach (var registration in registrations)
            registration.Register(this);

        _sealed = true;

        var codes = _codeNames.Values.Sum(names => names.Length);
        if (codes > Capacity)
            throw new InvalidOperationException(
                $"The RPC contract sets need {codes} codes, and the custom code space holds {Capacity}. Load fewer mods, or fewer contracts per mod.");

        ushort offset = 0;
        foreach (var set in _codeNames.OrderBy(set => set.Key.Kind).ThenBy(set => set.Key.Id, StringComparer.Ordinal))
        {
            var (kind, id) = set.Key;
            _offsets.Add(set.Key, offset);
            logger.LogInformation("Assigned offset {Offset} ({Count} codes) to {Kind} set {Id}", offset, set.Value.Length, kind, id);

            foreach (var name in set.Value)
            {
                if (kind != RpcContractKind.BetweenClientsRpc)
                    _messageNames.Add((RelayMessageCode.MinAnyCustomEvent + offset, $"{name} ({id})"));

                offset++;
            }
        }

        // The between-clients kind is the last, so its codes are the rest
        _betweenClientsStart = RelayMessageCode.MinAnyCustomEvent + (ushort)_messageNames.Count;
        _betweenClientsEnd = RelayMessageCode.MinAnyCustomEvent + offset;
    }

    /// <summary>Each code that goes through the server, with its RPC's or networked event's name.</summary>
    public IReadOnlyList<(RelayMessageCode Code, string Name)> MessageNames => _messageNames;

    /// <summary>What a set's own codes are moved by on the wire.</summary>
    /// <exception cref="InvalidOperationException">No registration declares the set.</exception>
    public ushort GetOffset(RpcContractKind kind, string id)
        => _offsets.TryGetValue((kind, id), out var offset)
            ? offset
            : throw new InvalidOperationException($"{kind} set {id} has no codes: no loaded mod registers it.");

    /// <summary>Whether the code belongs to a set relayed between clients, so it arrives with the sender's header.</summary>
    public bool IsRelayedBetweenClients(RelayMessageCode code) => code >= _betweenClientsStart && code < _betweenClientsEnd;

    void IRpcContractRegistry.RegisterServerRpcs(string id, params string[] codeNames)
        => Register(RpcContractKind.ServerRpc, id, codeNames);

    void IRpcContractRegistry.RegisterNetworkedEvents(string id, params string[] codeNames)
        => Register(RpcContractKind.NetworkedEvent, id, codeNames);

    void IRpcContractRegistry.RegisterBetweenClientsRpcs(string id, params string[] codeNames)
        => Register(RpcContractKind.BetweenClientsRpc, id, codeNames);

    // An assembly loaded into several load contexts registers its sets once in each, and those copies are one set
    private void Register(RpcContractKind kind, string id, string[] codeNames)
    {
        if (_sealed)
            throw new InvalidOperationException(
                $"{nameof(RpcContractRegistry)} finished construction, so {kind} set {id} cannot be registered any more. "
                + "Sets are registered by the registrations the registry is built from, and anything holding the finished "
                + "registry is entitled to assume the codes are settled.");

        if (!_codeNames.TryGetValue((kind, id), out var first))
            _codeNames.Add((kind, id), codeNames);
        else if (!first.SequenceEqual(codeNames))
            _logger.LogError(
                "{Kind} set {Id} is loaded twice with different messages, {First} and {Other}, so the copies were built from different sources and cannot share one set of codes. The first one counts.",
                kind, id, string.Join(", ", first), string.Join(", ", codeNames));
    }
}
