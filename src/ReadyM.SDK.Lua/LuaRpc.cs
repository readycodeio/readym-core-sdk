using Neo.IronLua;
using ReadyM.SDK.Attributes;

namespace ReadyM.SDK.Lua;

internal enum LuaDirection { ClientToServer, ServerToClient, ClientToClients }

internal sealed record LuaMessage(LuaDirection Direction, RelayMode? Mode, object[] Parameters)
{
    internal bool Receives(bool client) => client ? Direction != LuaDirection.ClientToServer : Direction == LuaDirection.ClientToServer;

    internal static LuaMessage Peer(object mode, object[] parameters)
        => LuaBindings.Unwrap(mode) is RelayMode routing && Enum.IsDefined(routing)
            ? new(LuaDirection.ClientToClients, routing, parameters)
            : throw new ArgumentException("ClientToClients takes a RelayMode before its payload types");
}

/// <summary>One contract table, shared between common.lua and the side script that handles its messages.</summary>
internal sealed class LuaRpc : LuaDeclared
{
    internal SortedDictionary<string, LuaMessage> Messages { get; } = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LuaHook> _requests = [];

    internal LuaRpc(string name, LuaTable messages) : base(name)
    {
        if (messages.Members.Count == 0 || ((IDictionary<object, object>)messages).Count != messages.Members.Count)
            throw new ArgumentException($"{name} takes a table of named messages");
        foreach (var (method, value) in messages.Members)
        {
            var what = $"{name}.{method}";
            if (!LuaReading.Identifier(method) || value is not LuaMessage message)
                throw new ArgumentException($"Invalid RPC declaration {what}");
            Messages.Add(method, message with
            {
                Parameters = [.. message.Parameters.Select(type => LuaReading.Reference(type, what))],
            });
        }
    }

    protected override object OnIndex(object key) => throw new MissingMemberException($"{Name}.{key} is not available on this side");

    internal void Bind(LuaMod mod, object handler)
    {
        var client = handler is ReadyM.Api.Multiplayer.RPC.RpcBase;
        foreach (var (method, message) in Messages)
        {
            if (message.Receives(client))
            {
                var hook = new LuaHook(mod);
                _requests.Add(method, hook);
                this["On" + method] = new Func<LuaTable, object, Action>(hook.Subscribe);
            }
            if (client ? message.Direction != LuaDirection.ServerToClient : message.Direction == LuaDirection.ServerToClient)
            {
                var send = "Send" + method;
                this[send] = ((LuaGlobals)mod.Globals).Callback(values =>
                {
                    if (values is not [LuaTable receiver, .. var arguments] || !ReferenceEquals(receiver, this)
                        || arguments.Length != message.Parameters.Length + (client ? 0 : 1))
                        throw new ArgumentException($"{Name}.{send} takes {(client ? "" : "a recipient and ")}{message.Parameters.Length} arguments");
                    try
                    {
                        mod.Bindings.Members(handler.GetType()).Call(handler, send, arguments);
                    }
                    catch (ArgumentException error)
                    {
                        throw new ArgumentException($"{Name}.{send}: {error.Message}", error);
                    }
                });
            }
        }
    }

    internal void Dispatch(string method, object?[] arguments)
        => _requests[method].Invoke(arguments);
}
