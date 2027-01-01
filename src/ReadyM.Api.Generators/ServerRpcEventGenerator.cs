using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ReadyM.Api.Generators.Derive.CSharp.RpcParameters;

namespace ReadyM.Api.Generators;

/// <summary>
/// Mirror of the server handler generator, on a client mod project. Per RPC name, for each
/// <c>[RpcHandlersFor]</c> class emits the declared legs: request (c-&gt;s) as a Send(...), response
/// (s-&gt;c) as an On(...) handler + dispatch, and peer-to-peer (c-&gt;cs) as both. A one-way RPC only
/// produces its declared leg.
/// </summary>
[Generator]
internal class ServerRpcEventGenerator : IIncrementalGenerator
{
    private const string ClientBaseClassName = "RpcBase";
    private const string ServerSideBaseClassName = "ServerRpcHandlersBase";
    private const string ManifestClassName = "ServerRpcManifest";
    private const string RpcBaseFqn = "global::ReadyM.Api.Multiplayer.RPC.RpcBase";
    private const string PlayerIdFqn = "global::ReadyM.Api.Idents.PlayerId";
    private const string SenderParameterName = "sender";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var eventClasses = context.SyntaxProvider
            .CreateSyntaxProvider(Predicate, Transform)
            .Where(x => x is not null)
            .Collect();

        context.RegisterSourceOutput(eventClasses, static (ctx, classes) => GenerateSources(ctx, classes));
    }

    private static bool Predicate(SyntaxNode node, CancellationToken _) =>
        node is ClassDeclarationSyntax cls &&
        (cls.AttributeLists.Count > 0 || cls.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword)));

    /// <summary>The class a generator will complete, or null.</summary>
    private static INamedTypeSymbol? Transform(
        GeneratorSyntaxContext context, CancellationToken _)
    {
        INamedTypeSymbol? none = null;

        if (context.Node is not ClassDeclarationSyntax)
            return none;

        var classSymbol = context.SemanticModel.GetDeclaredSymbol(context.Node) as INamedTypeSymbol;
        if (classSymbol is null || !ServerRpcModel.MayImplement(classSymbol))
            return none;

        INamedTypeSymbol? found = classSymbol;

        // A class that writes the client's base is this side's wherever it is compiled, which is how a
        // project that can also reach the server SDK, such as the relay's tests, declares a client.
        if (DerivesFrom(classSymbol, ClientBaseClassName))
            return found;

        if (DerivesFrom(classSymbol, ServerSideBaseClassName))
            return none;

        // Otherwise the attribute is what makes a class an RPC client, since the base is written
        // here. Both sides name their contracts the same way, so the compilation decides which side
        // a class that says nothing else is on: only a server mod can reach the server SDK.
        return ServerRpcModel.HasServerRpcFor(classSymbol)
               && !ServerRpcHandlerGenerator.IsServerSide(context.SemanticModel.Compilation)
            ? found
            : none;
    }


    private static bool DerivesFrom(INamedTypeSymbol symbol, string baseName)
    {
        var current = symbol.BaseType;
        while (current is not null)
        {
            if (current.Name == baseName) return true;
            current = current.BaseType;
        }

        return false;
    }

    /// <summary>
    /// Whether the mod wrote a base of its own. When it did not, the generated half supplies one,
    /// which is what lets a class name only the contracts it implements.
    /// </summary>
    private static bool HasOwnBase(INamedTypeSymbol symbol) =>
        symbol.BaseType is not null && symbol.BaseType.SpecialType != SpecialType.System_Object;

    private static void GenerateSources(
        SourceProductionContext context,
        ImmutableArray<INamedTypeSymbol?> rawClasses)
    {
        // Each class names its own contract set, so a mod can host clients for several of them.
        // Every part of a class is found, and each says what the whole class is.
        foreach (var classSymbol in rawClasses.Where(c => c is not null).Select(c => c!).Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default))
        {
            if (!ServerRpcModel.TryResolveContracts(context, classSymbol, out var contractsType, out var manifest))
                continue;

            var manifestFqn = $"global::{manifest.ContainingNamespace.ToDisplayString()}.{ManifestClassName}";

            // Class-scoped: only the legs the named contracts class declares, even when the manifest
            // covers several contract classes from the same assembly.
            var directions = ServerRpcModel.ResolveDirections(new[] { contractsType });

            var rpcs = ServerRpcModel.ManifestNames(manifest)
                .Where(directions.ContainsKey)
                .Select(name =>
                {
                    directions.TryGetValue(name, out var dir);
                    return new Rpc(name, dir.ClientToServer, dir.ServerToClient, dir.ClientToClients);
                })
                .ToList();

            GenerateEventClass(context, classSymbol, rpcs, manifestFqn);
        }
    }

    private static void GenerateEventClass(
        SourceProductionContext context,
        INamedTypeSymbol classSymbol,
        List<Rpc> rpcs,
        string manifestFqn)
    {
        var ns = classSymbol.ContainingNamespace.ToDisplayString();
        var className = classSymbol.Name;
        var fullClassName = classSymbol.ToDisplayString();
        var baseList = HasOwnBase(classSymbol) ? string.Empty : $" : {RpcBaseFqn}";

        var sb = new StringBuilder($$"""
// <auto-generated/>
using System;
using LiteNetLib;
using LiteNetLib.Utils;
using ReadyM.Api.Multiplayer;
using ReadyM.Api.Multiplayer.Protocol;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.Extensions;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.Native.Serialization;

namespace {{ns}};

partial class {{className}}{{baseList}}
{

""");

        var side = new RpcSide(className, "global::ReadyM.SDK.Entities.RpcShapeSerializationHelper", "return;");
        var buffers = new StringBuilder();
        var disposeBuffers = new StringBuilder();
        var fromServer = new StringBuilder();
        var fromClients = new StringBuilder();
        var initCalls = new StringBuilder();
        var deinitCalls = new StringBuilder();
        var serverOffset = $"{manifestFqn}.Offset";
        var clientOffset = $"{manifestFqn}.ClientOffset";

        foreach (var rpc in rpcs)
        {
            var codeRef = $"{manifestFqn}.{rpc.Name}Code";

            // c->cs: the client both sends and receives, and the relay decides who else hears it.
            if (rpc.PeerToPeer is not null)
            {
                EmitRelaySender(sb, rpc.PeerToPeer, side, codeRef, clientOffset, ServerRpcModel.RelayModeOf(rpc.PeerToPeer));
                EmitReceive(sb, buffers, disposeBuffers, fromClients, rpc.PeerToPeer, side, codeRef, classSymbol, withSender: true);

                Register(initCalls, deinitCalls, codeRef, clientOffset, "Client", "OnClientEvent");

                continue;
            }

            // c->s: emit the sender.
            if (rpc.Request is not null)
                EmitServerSender(sb, rpc.Request, side, codeRef, serverOffset);

            // s->c: client receives, so emit the handler stub, dispatch branch and (de)registration.
            if (rpc.Response is not null)
            {
                EmitReceive(sb, buffers, disposeBuffers, fromServer, rpc.Response, side, codeRef, classSymbol, withSender: false);

                Register(initCalls, deinitCalls, codeRef, serverOffset, "Server", "OnServerEvent");
            }
        }

        sb.AppendLine($$"""
    private void OnServerEvent(ServerEventHeader __header, NetDataReader __reader)
    {
        switch ((RelayMessageCode)(__header.EventCode - {{serverOffset}}))
        {
        {{fromServer}}
            default:
                __reader.Release();
                break;
        }
    }
""");

        if (fromClients.Length > 0)
        {
            sb.AppendLine($$"""

    private void OnClientEvent(CustomRelayEventHeader __header, NetDataReader __reader)
    {
        switch ((RelayMessageCode)(__header.EventCode - {{clientOffset}}))
        {
        {{fromClients}}
            default:
                __reader.Release();
                break;
        }
    }
""");
        }

        sb.AppendLine($$"""

    protected override void InitRpc()
    {
{{initCalls}}
    }

    protected override void DeInitRpc()
    {
{{deinitCalls}}
{{disposeBuffers}}
    }

{{buffers}}
""");

        RpcRegistrationEmitter.Emit(sb, classSymbol, RpcBaseFqn);

        sb.AppendLine("""
}
""");

        context.AddSource(
            $"{fullClassName.Replace('.', '_')}_RpcEvents.g.cs",
            sb.ToString());
    }

    private static void Register(
        StringBuilder initCalls,
        StringBuilder deinitCalls,
        string codeRef,
        string offsetRef,
        string space,
        string handler)
    {
        if (initCalls.Length > 0) initCalls.AppendLine();
        initCalls.Append($"""
        RelayClient.Add{space}RpcMessageHandler({codeRef} + {offsetRef}, {handler}, takesOwnership: true);
""");

        if (deinitCalls.Length > 0) deinitCalls.AppendLine();
        deinitCalls.Append($"""
        RelayClient.Remove{space}RpcMessageHandler({codeRef} + {offsetRef}, {handler});
""");
    }

    private static void EmitServerSender(StringBuilder sb, IMethodSymbol method, RpcSide side, string codeRef, string offsetRef)
        => EmitSender(
            sb, method, side,
            $"RelayMessage.ToServer({codeRef} + {offsetRef}, DeliveryMethod.ReliableOrdered)",
            guardOnPlayerId: false);

    /// <summary>
    /// The peer-to-peer sender. The message carries the local player as its sender, so there is
    /// nothing to send before the relay has given this client an id.
    /// </summary>
    private static void EmitRelaySender(
        StringBuilder sb, IMethodSymbol method, RpcSide side, string codeRef, string offsetRef, byte relayMode)
        => EmitSender(
            sb, method, side,
            $"RelayMessage.ByRelayMode({codeRef} + {offsetRef}, RelayClient.PlayerId.Value, (byte){relayMode}, DeliveryMethod.ReliableOrdered)",
            guardOnPlayerId: true);

    /// <summary>
    /// The locals carry a prefix nobody would write, since every other name in here comes from the
    /// contract and a payload called "writer" would otherwise shadow the one being written to.
    /// </summary>
    private static void EmitSender(StringBuilder sb, IMethodSymbol method, RpcSide side, string buildMessage, bool guardOnPlayerId)
    {
        sb.AppendLine($$"""
    public void Send{{method.Name}}({{RpcPayloadEmitter.ParameterList(method)}})
    {
""");

        if (guardOnPlayerId)
        {
            sb.AppendLine("""
        if (!RelayClient.PlayerId.HasValue)
            return;

""");
        }

        sb.AppendLine($"""
        var __rpc = {buildMessage};
        var __writer = __rpc.Writer;
""");

        RpcPayloadEmitter.EmitWrite(sb, method, side);

        sb.AppendLine("""
        RelayClient.SendMessage(__rpc);
    }

""");
    }

    private static void EmitReceive(
        StringBuilder sb,
        StringBuilder buffers,
        StringBuilder disposeBuffers,
        StringBuilder dispatchBranches,
        IMethodSymbol method,
        RpcSide side,
        string codeRef,
        INamedTypeSymbol classSymbol,
        bool withSender)
    {
        EmitReceiveHandlerStub(sb, method, withSender);
        EmitDispatchBranch(dispatchBranches, method, side, codeRef, classSymbol, withSender);
        RpcPayloadEmitter.EmitBuffers(buffers, method, side);
        RpcPayloadEmitter.EmitDisposeBuffers(disposeBuffers, method, side);
    }

    private static void EmitReceiveHandlerStub(StringBuilder sb, IMethodSymbol method, bool withSender)
    {
        var payloadParamList = RpcPayloadEmitter.ParameterList(method);

        // A server RPC needs no sender: it is always the server. A peer-to-peer one is handed the
        // player it came from, which is the one thing the receiver cannot work out for itself.
        var stubParams = withSender
            ? method.Parameters.Length > 0
                ? $"{PlayerIdFqn} {SenderParameterName}, {payloadParamList}"
                : $"{PlayerIdFqn} {SenderParameterName}"
            : payloadParamList;

        // Unimplemented stubs drop, so a class may implement any subset.
        sb.AppendLine($"""
    partial void On{method.Name}({stubParams});

""");
    }

    private static void EmitDispatchBranch(
        StringBuilder dispatchBranches,
        IMethodSymbol method,
        RpcSide side,
        string codeRef,
        INamedTypeSymbol classSymbol,
        bool withSender)
    {
        dispatchBranches.AppendLine($$"""
            case {{codeRef}}:
            {
""");

        // Read off the header here rather than inside the callback, so the game thread is handed a
        // value instead of a reference to a struct the reader loop has moved on from.
        if (withSender)
            dispatchBranches.AppendLine($"""
                var {SenderParameterName} = __header.Sender;
""");

        var mod = classSymbol.ContainingAssembly.Name;
        var from = withSender ? "player {Sender}" : "the server";
        var fromArg = withSender ? $", {SenderParameterName}" : "";
        var arguments = RpcPayloadEmitter.Arguments(method, side);
        var dispatchArgs = string.Join(", ", withSender ? new[] { SenderParameterName }.Concat(arguments) : arguments);

        // Read on the game thread too, where the world an entity is looked up in is not changing under the lookup. The
        // game thread is handed the reader itself, and releases it.
        dispatchBranches.AppendLine("""
                RunOnGameThread(() =>
                {
                    try
                    {
""");

        RpcPayloadEmitter.EmitRead(dispatchBranches, method, side, "                        ", mod, (from, fromArg));

        dispatchBranches.AppendLine($$"""
                        try
                        {
                            On{{method.Name}}({{dispatchArgs}});
                        }
                        catch (Exception __exception)
                        {
                            global::Microsoft.Extensions.Logging.LoggerExtensions.LogError(base.Logger, __exception, "RPC handler {Handler} of mod '{Mod}' threw for {Rpc} from {{from}}, this message is skipped", "{{side.ClassName}}.On{{method.Name}}", "{{mod}}", "{{method.Name}}"{{fromArg}});
                        }
                    }
                    finally
                    {
                        __reader.Release();
                    }
                });
                break;
            }
""");
    }

    private sealed class Rpc(string name, IMethodSymbol? request, IMethodSymbol? response, IMethodSymbol? peerToPeer)
    {
        public string Name { get; } = name;
        public IMethodSymbol? Request { get; } = request;
        public IMethodSymbol? Response { get; } = response;
        public IMethodSymbol? PeerToPeer { get; } = peerToPeer;
    }
}
