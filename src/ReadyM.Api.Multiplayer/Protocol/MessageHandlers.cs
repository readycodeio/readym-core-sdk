using System;
using LiteNetLib.Utils;
using Microsoft.Extensions.Logging;
using ReadyM.Api.Multiplayer.Extensions;
using ReadyM.Api.Multiplayer.Protocol.Enums;

namespace ReadyM.Api.Multiplayer.Protocol;

/// <summary>
/// A set of message handlers; the default value is the empty one. Adding or removing a handler replaces one of the two
/// arrays and never changes it, since handlers are added on one thread and invoked on another. Invoking allocates nothing,
/// except the copies that several owners of one message need.
/// </summary>
internal readonly struct MessageHandlers<THandler>
    where THandler : Delegate
{
    // Null when there are none
    private readonly THandler[]? _observers;
    private readonly THandler[]? _owners;

    private MessageHandlers(THandler[]? observers, THandler[]? owners)
    {
        _observers = observers;
        _owners = owners;
    }

    public bool IsEmpty => _observers is null && _owners is null;

    public bool Contains(THandler handler) => IndexOf(_observers, handler) >= 0 || IndexOf(_owners, handler) >= 0;

    public MessageHandlers<THandler> Add(THandler handler, bool takesOwnership)
        => takesOwnership ? new(_observers, With(_owners, handler)) : new(With(_observers, handler), _owners);

    /// <summary>Without <paramref name="handler"/>, or the same when it is not here. One added twice is removed once.</summary>
    public MessageHandlers<THandler> Remove(THandler handler)
    {
        var owner = IndexOf(_owners, handler);
        return owner >= 0
            ? new(_observers, Without(_owners!, owner))
            : new(IndexOf(_observers, handler) is >= 0 and var observer ? Without(_observers!, observer) : _observers, _owners);
    }

    /// <summary>
    /// Gives a message to the handlers of its code and to those of any code, the ones that do not take ownership first. The
    /// reader is not the caller's any more.
    /// </summary>
    /// <param name="invoke">Calls one handler with <paramref name="state"/>. Static, so that a message needs no closure.</param>
    public static void Invoke<TState>(
        MessageHandlers<THandler> ofCode, MessageHandlers<THandler> ofAny, NetDataReader reader, RelayMessageCode code, TState state,
        Action<THandler, TState, NetDataReader> invoke, ILogger logger)
    {
        var start = reader.Position;

        foreach (var observer in ofCode._observers.AsSpan())
            InvokeObserver(observer);
        foreach (var observer in ofAny._observers.AsSpan())
            InvokeObserver(observer);

        var ownersLeft = ofCode._owners.AsSpan().Length + ofAny._owners.AsSpan().Length;
        if (ownersLeft == 0)
            reader.Release();

        foreach (var owner in ofCode._owners.AsSpan())
            InvokeOwner(owner);
        foreach (var owner in ofAny._owners.AsSpan())
            InvokeOwner(owner);

        void InvokeObserver(THandler handler)
        {
            InvokeOne(handler, reader);
            reader.SetPosition(start);
        }

        // Each owner releases its reader, maybe before the next one runs, so no two may share one: the last gets the
        // message itself, and each one before it a copy
        void InvokeOwner(THandler handler)
            => InvokeOne(handler, --ownersLeft == 0 ? reader : new NetDataReader(reader.RawData.AsSpan(start, reader.AvailableBytes).ToArray()));

        void InvokeOne(THandler handler, NetDataReader given)
        {
            try
            {
                invoke(handler, state, given);
            }
            catch (Exception ex)
            {
                // Not released here: an owner may have released its reader or scheduled it before it threw
                logger.LogError(ex, "A handler of message {Code} failed", code);
            }
        }
    }

    private static int IndexOf(THandler[]? handlers, THandler handler) => handlers is null ? -1 : Array.LastIndexOf(handlers, handler);

    private static THandler[] With(THandler[]? handlers, THandler handler) => handlers is null ? [handler] : [.. handlers, handler];

    private static THandler[]? Without(THandler[] handlers, int index)
        => handlers.Length == 1 ? null : [.. handlers.AsSpan(0, index), .. handlers.AsSpan(index + 1)];
}
