using System.Text;

namespace ReadyM.SDK.Lua;

/// <summary>Emit the same declarations and partial handlers that the SDK generators consume in a C# mod.</summary>
internal static class LuaRpcSource
{
    private static string Parameters(string ns, LuaMessage message)
        => string.Join(", ", message.Parameters.Select((type, i) => $"{LuaModSource.Name(ns, type)} arg{i}"));

    internal static void Contracts(StringBuilder source, string ns, LuaRpc rpc)
    {
        source.AppendLine("[RpcContracts]");
        source.AppendLine($"public static partial class {rpc.Name}");
        source.AppendLine("{");
        foreach (var (method, message) in rpc.Messages)
        {
            var routing = message.Mode is { } mode ? $"(RelayMode.{mode})" : "";
            source.AppendLine($"    [{message.Direction}{routing}] public static partial void {method}({Parameters(ns, message)});");
        }
        source.AppendLine("}");
    }

    internal static void Handlers(StringBuilder source, string ns, LuaRpc rpc)
    {
        source.AppendLine($"[RpcHandlersFor(typeof({rpc.Name}))]");
        source.AppendLine($"public sealed partial class {rpc.Name}Handlers(LuaScript script)");
        source.AppendLine("{");
        foreach (var (method, message) in rpc.Messages.Where(entry => entry.Value.Direction == LuaDirection.ClientToServer))
        {
            var payload = message.Parameters.Length == 0 ? "" : ", " + Parameters(ns, message);
            var arguments = string.Concat(message.Parameters.Select((_, i) => $", arg{i}"));
            source.AppendLine($"    partial void On{method}(global::ReadyM.Relay.Server.Sdk.Rpc.RpcContext context{payload})");
            source.AppendLine($"        => script.Mod.DispatchRpc(\"{rpc.Name}\", \"{method}\", context{arguments});");
        }
        source.AppendLine("}");
    }
}
