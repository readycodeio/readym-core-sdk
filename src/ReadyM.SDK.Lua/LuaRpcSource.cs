using System.Text;

namespace ReadyM.SDK.Lua;

/// <summary>Emit the same declarations and partial handlers that the SDK generators consume in a C# mod.</summary>
internal static class LuaRpcSource
{
    private static IEnumerable<string> Parameters(string ns, LuaMessage message)
        => message.Parameters.Select((type, i) => $"{LuaModSource.Name(ns, type)} arg{i}");

    internal static void Contracts(StringBuilder source, string ns, LuaRpc rpc)
    {
        source.AppendLine("[RpcContracts]");
        source.AppendLine($"public static partial class {rpc.Name}");
        source.AppendLine("{");
        foreach (var (method, message) in rpc.Messages)
        {
            var routing = message.Mode is { } mode ? $"(RelayMode.{mode})" : "";
            source.AppendLine($"    [{message.Direction}{routing}] public static partial void {method}({string.Join(", ", Parameters(ns, message))});");
        }
        source.AppendLine("}");
    }

    internal static void Handlers(StringBuilder source, string ns, LuaRpc rpc, string side)
    {
        source.AppendLine($"[RpcHandlersFor(typeof({rpc.Name}))]");
        source.AppendLine($"public sealed partial class {rpc.Name}Handlers(LuaScript script)");
        source.AppendLine("{");
        foreach (var (method, message) in rpc.Messages.Where(entry => entry.Value.Receives(side == "Client")))
        {
            var parameters = Parameters(ns, message);
            var arguments = string.Concat(message.Parameters.Select((_, i) => $", arg{i}"));
            if (message.Direction == LuaDirection.ClientToClients)
            {
                parameters = parameters.Prepend("global::ReadyM.Api.Idents.PlayerId sender");
                arguments = ", sender" + arguments;
            }
            else if (message.Direction == LuaDirection.ClientToServer)
            {
                parameters = parameters.Prepend("global::ReadyM.Relay.Server.Sdk.Rpc.RpcContext context");
                arguments = ", context" + arguments;
            }
            source.AppendLine($"    partial void On{method}({string.Join(", ", parameters)})");
            source.AppendLine($"        => script.Mod.DispatchRpc(\"{rpc.Name}\", \"{method}\"{arguments});");
        }
        source.AppendLine("}");
    }
}
