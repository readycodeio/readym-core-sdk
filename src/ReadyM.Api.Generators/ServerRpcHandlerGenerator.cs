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
/// Runs on a server mod project. Per RPC name, for each <c>ServerRpcHandlersBase</c> class emits the
/// declared legs: request (c-&gt;s) as an On(RpcContext, ...) handler + dispatch, and response (s-&gt;c)
/// as a Send(PlayerId, ...). A one-way RPC only produces the leg it declares.
/// </summary>
[Generator]
internal class ServerRpcHandlerGenerator : IIncrementalGenerator
{
    private const string BaseClassName = "ServerRpcHandlersBase";
    private const string ClientBaseClassName = "RpcBase";
    private const string BaseTypeMetadataName = "ReadyM.Relay.Server.Sdk.Rpc.ServerRpcHandlersBase";
    private const string BaseFqn = "global::ReadyM.Relay.Server.Sdk.Rpc.ServerRpcHandlersBase";
    private const string ManifestClassName = "ServerRpcManifest";
    private const string RpcContextFqn = "global::ReadyM.Relay.Server.Sdk.Rpc.RpcContext";
    private const string PlayerIdFqn = "global::ReadyM.Api.Idents.PlayerId";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var handlerClasses = context.SyntaxProvider
            .CreateSyntaxProvider(Predicate, Transform)
            .Where(x => x is not null)
            .Collect();

        context.RegisterSourceOutput(handlerClasses, static (ctx, classes) => GenerateSources(ctx, classes));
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

        if (DerivesFrom(classSymbol, BaseClassName))
            return found;

        // Both sides of an RPC name their contracts the same way and a class need not say which
        // side it is, so the compilation does: only a server mod references the base below. A class
        // that writes the client's base is that side's, wherever it is compiled.
        return ServerRpcModel.HasServerRpcFor(classSymbol)
               && !DerivesFrom(classSymbol, ClientBaseClassName)
               && IsServerSide(context.SemanticModel.Compilation)
            ? found
            : none;
    }


    /// <summary>Whether this compilation is a server mod, which is what the server SDK being
    /// reachable means. A client mod never references it.</summary>
    internal static bool IsServerSide(Compilation compilation) =>
        compilation.GetTypeByMetadataName(BaseTypeMetadataName) is not null;

    /// <summary>
    /// Whether the mod wrote a base of its own. When it did not, the generated half supplies one,
    /// which is what lets a class name only the contracts it implements.
    /// </summary>
    private static bool HasOwnBase(INamedTypeSymbol symbol) =>
        symbol.BaseType is not null && symbol.BaseType.SpecialType != SpecialType.System_Object;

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

    private static void GenerateSources(
        SourceProductionContext context,
        ImmutableArray<INamedTypeSymbol?> rawClasses)
    {
        // Each class names its own contract set, so a mod can host handlers for several of them.
        // Every part of a class is found, and each says what the whole class is.
        foreach (var classSymbol in rawClasses.Where(c => c is not null).Select(c => c!).Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default))
        {
            if (!ServerRpcModel.TryResolveContracts(context, classSymbol, out var contractsType, out var manifest))
                continue;

            var manifestFqn = $"global::{manifest.ContainingNamespace.ToDisplayString()}.{ManifestClassName}";

            // Class-scoped: only the legs the named contracts class declares, even when the manifest
            // covers several contract classes from the same assembly.
            var directions = ServerRpcModel.ResolveDirections([contractsType]);

            var rpcs = ServerRpcModel.ManifestNames(manifest)
                .Where(directions.ContainsKey)
                .Select(name =>
                {
                    directions.TryGetValue(name, out var dir);
                    return (Name: name, Request: dir.ClientToServer, Response: dir.ServerToClient);
                })
                .ToList();

            GenerateHandlerClass(context, classSymbol, rpcs, manifestFqn);
        }
    }

    private static void GenerateHandlerClass(
        SourceProductionContext context,
        INamedTypeSymbol classSymbol,
        List<(string Name, IMethodSymbol? Request, IMethodSymbol? Response)> rpcs,
        string manifestFqn)
    {
        var ns = classSymbol.ContainingNamespace.ToDisplayString();
        var className = classSymbol.Name;
        var fullClassName = classSymbol.ToDisplayString();
        var baseList = HasOwnBase(classSymbol) ? string.Empty : $" : {BaseFqn}";

        var sb = new StringBuilder($$"""
// <auto-generated/>
using System;
using LiteNetLib;
using LiteNetLib.Utils;
using ReadyM.Api.Multiplayer.Protocol;
using ReadyM.Api.Multiplayer.Extensions;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.Native.Serialization;
using ReadyM.Relay;

namespace {{ns}};

partial class {{className}}{{baseList}}
{

""");

        var side = new RpcSide(className, "global::ReadyM.SDK.Server.Entities.ServerRpcShapeSerializationHelper", "break;");
        var buffers = new StringBuilder();
        var disposeBuffers = new StringBuilder();
        var dispatchCases = new StringBuilder();
        var initCalls = new StringBuilder();
        var deinitCalls = new StringBuilder();

        foreach (var (eventName, request, response) in rpcs)
        {
            var codeRef = $"{manifestFqn}.{eventName}Code";
            var codeRefWithOffset = $"{codeRef} + {manifestFqn}.Offset";

            // s->c: emit the sender.
            if (response is not null)
                EmitSender(sb, response, side, codeRefWithOffset);

            // c->s: server receives, so emit the handler stub, dispatch case and (de)registration.
            if (request is not null)
            {
                EmitReceiveHandlerStub(sb, request);
                EmitDispatchCase(dispatchCases, request, side, codeRef, classSymbol);
                RpcPayloadEmitter.EmitBuffers(buffers, request, side);
                RpcPayloadEmitter.EmitDisposeBuffers(disposeBuffers, request, side);

                if (initCalls.Length > 0) initCalls.AppendLine();
                initCalls.Append($"""
        Rpc.AddServerRpcMessageHandler({codeRef} + {manifestFqn}.Offset, OnServerRpcEventHandler);
""");
                if (deinitCalls.Length > 0) deinitCalls.AppendLine();
                deinitCalls.Append($"""
        Rpc.RemoveServerRpcMessageHandler({codeRef} + {manifestFqn}.Offset, OnServerRpcEventHandler);
""");
            }
        }

        sb.AppendLine($$"""
    private void OnServerRpcEventHandler(ServerEventHeader __header, global::ReadyM.Api.Idents.DimensionId __dimension, NetDataReader __reader)
    {
        switch ((RelayMessageCode)(__header.EventCode - {{manifestFqn}}.Offset))
        {
    {{dispatchCases}}
            default:
                break;
        }
    }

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

        RpcRegistrationEmitter.Emit(sb, classSymbol, BaseFqn);

        sb.AppendLine("""
}
""");

        context.AddSource(
            $"{fullClassName.Replace('.', '_')}_RpcHandlers.g.cs",
            sb.ToString());
    }

    private static void EmitSender(StringBuilder sb, IMethodSymbol method, RpcSide side, string codeRef)
    {
        var sendParamList = method.Parameters.Length > 0
            ? $"{PlayerIdFqn} recipient, {RpcPayloadEmitter.ParameterList(method)}"
            : $"{PlayerIdFqn} recipient";

        sb.AppendLine($$"""
    public void Send{{method.Name}}({{sendParamList}})
    {
        var __writer = new NetDataWriter();
        global::ReadyM.Api.Serialization.VarUShortExtensions.PutVarUShort(__writer, (ushort)({{codeRef}}));
""");

        RpcPayloadEmitter.EmitWrite(sb, method, side);

        sb.AppendLine("""
        Rpc.SendToOne(recipient, __writer, DeliveryMethod.ReliableOrdered);
    }

""");
    }

    private static void EmitReceiveHandlerStub(StringBuilder sb, IMethodSymbol method)
    {
        var stubParams = method.Parameters.Length > 0
            ? $"{RpcContextFqn} context, {RpcPayloadEmitter.ParameterList(method)}"
            : $"{RpcContextFqn} context";

        // Unimplemented partial stubs are dropped, so a class may implement any subset.
        sb.AppendLine($"""
    partial void On{method.Name}({stubParams});

""");
    }

    private static void EmitDispatchCase(
        StringBuilder dispatchCases, IMethodSymbol method, RpcSide side, string codeRef, INamedTypeSymbol classSymbol)
    {
        dispatchCases.AppendLine($$"""
            case {{codeRef}}:
            {
""");

        // The server handles a message on the thread the world is updated on, so an entity is looked up as it is read.
        var mod = classSymbol.ContainingAssembly.Name;
        RpcPayloadEmitter.EmitRead(dispatchCases, method, side, "                ", mod, ("player {Sender}", ", __header.Sender"));

        // The relay hands the sender's dimension over with the message; the handler receives it in its context.
        var dispatchArgs = string.Join(", ", new[] { $"new {RpcContextFqn}(__header.Sender, __dimension)" }.Concat(RpcPayloadEmitter.Arguments(method, side)));

        dispatchCases.AppendLine($$"""
                try
                {
                    On{{method.Name}}({{dispatchArgs}});
                }
                catch (Exception __exception)
                {
                    global::Microsoft.Extensions.Logging.LoggerExtensions.LogError(base.Logger, __exception, "RPC handler {Handler} of mod '{Mod}' threw for {Rpc} from player {Sender}, this message is skipped", "{{side.ClassName}}.On{{method.Name}}", "{{mod}}", "{{method.Name}}", __header.Sender);
                }
                break;
            }
""");
    }
}
